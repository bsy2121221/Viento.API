using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.DataAccess.IRepositories.Fulfilment;
using Viento.DataAccess.IRepositories.Identity;
using Viento.Models.Common;
using Viento.Models.Fulfilment;
using Viento.Models.Ordering;
using Viento.Models.Payments;
using Viento.Services.Commerce;
using Viento.Services.Notifications;
using Viento.Services.Sellers;

namespace Viento.Services.Fulfilment;

/// <summary>
/// Refunds. Online orders are refunded to the original payment through the gateway (retried by the background job
/// until it succeeds or the attempts run out); cash-on-delivery refunds are paid by the admin to the buyer's bank
/// account and closed with the UTR. When a refund completes, the order's RefundedTotal / PaymentStatus is updated once
/// and the buyer is told.
/// </summary>
public interface IRefundService
{
    Task<PagedResult<RefundResponse>> ListAsync(RefundListQuery query, CancellationToken cancellationToken = default);
    Task<Result<RefundResponse>> GetAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Admin: the full bank account of a cash-on-delivery refund, to make the transfer. Logged.</summary>
    Task<Result<RefundBankDetailsResponse>> GetBankDetailsAsync(long id, long adminUserId, CancellationToken cancellationToken = default);

    Task<Result<RefundResponse>> MarkPaidAsync(long id, MarkRefundPaidRequest request, long adminUserId, CancellationToken cancellationToken = default);
    Task<Result<RefundResponse>> RetryAsync(long id, long adminUserId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PaidNotPlacedResponse>> ListPaidNotPlacedAsync(CancellationToken cancellationToken = default);
    Task<Result<RefundResponse>> RefundPaidNotPlacedAsync(Guid intentId, long adminUserId, CancellationToken cancellationToken = default);

    /// <summary>Background job: sends new gateway refunds, retries failed ones, checks pending ones. Returns how many completed.</summary>
    Task<int> ProcessDueAsync(CancellationToken cancellationToken = default);
}

/// <summary>Bank account (already encrypted) for a cash-on-delivery refund.</summary>
internal sealed record RefundBank(string HolderName, string AccountEncrypted, string Last4, string Ifsc);

internal sealed record OrderRefundInput(
    long OrderId,
    string OrderNumber,
    long UserId,
    PaymentMethod PaymentMethod,
    decimal Amount,
    string Reason,
    string RefType,
    long? RefId,
    string IdempotencyKey,
    long? CreatedBy,
    RefundBank? Bank,
    decimal ReverseShippingCost = 0,
    decimal CustomerReturnShippingDeduction = 0);

/// <summary>Used by fulfilment and returns inside their own unit of work.</summary>
internal interface IRefundCreator
{
    /// <summary>Creates the refund row (Pending) in the caller's unit of work. Null when nothing is refundable.</summary>
    Task<long?> CreateForOrderAsync(OrderRefundInput input, CancellationToken cancellationToken = default);

    /// <summary>After the caller committed: sends a gateway refund. Never throws (failures are retried by the job).</summary>
    Task ProcessSafelyAsync(long refundId, CancellationToken cancellationToken = default);

    /// <summary>Gateway webhook (refund.processed / refund.failed).</summary>
    Task<string> HandleGatewayRefundAsync(GatewayRefund refund, CancellationToken cancellationToken = default);
}

internal sealed class RefundService(
    IRefundRepository refunds,
    IFulfilmentRepository fulfilment,
    IPaymentRepository payments,
    IPaymentGateway gateway,
    IUserRepository users,
    IOutboxRepository outbox,
    IUnitOfWork unitOfWork,
    IBankAccountProtector protector,
    IOptions<FulfilmentOptions> options,
    ILogger<RefundService> logger) : IRefundService, IRefundCreator
{
    private readonly FulfilmentOptions _options = options.Value;
    private static readonly Error NotFound = Error.NotFound("Payments.RefundNotFound", "Refund not found.");

    // ---------------------------------------------------------------- Creating

    public async Task<long?> CreateForOrderAsync(OrderRefundInput input, CancellationToken cancellationToken = default)
    {
        if (input.Amount <= 0) return null;

        RefundWrite write;
        if (input.PaymentMethod == PaymentMethod.Online)
        {
            var intent = await payments.GetAsync(null, null, null, input.OrderId, null, cancellationToken)
                         ?? throw new BusinessException(Error.Conflict("Payments.PaymentNotFound", "The online payment for this order was not found."));
            var captured = intent.Transactions.FirstOrDefault(t => t.Status == PaymentTransactionStatus.Captured)
                           ?? throw new BusinessException(Error.Conflict("Payments.PaymentNotFound", "The online payment for this order was not found."));
            write = new RefundWrite
            {
                Method = RefundMethod.Source,
                PaymentIntentId = intent.Intent.Id,
                Gateway = intent.Intent.Gateway,
                GatewayPaymentId = captured.GatewayPaymentId,
            };
        }
        else
        {
            if (input.Bank is null)
                throw new BusinessException(Error.Validation("Payments.BankDetailsRequired", "Bank details are needed to refund a cash on delivery order."));
            write = new RefundWrite
            {
                Method = RefundMethod.BankTransfer,
                BankHolderName = input.Bank.HolderName,
                BankAccountEncrypted = input.Bank.AccountEncrypted,
                BankAccountLast4 = input.Bank.Last4,
                BankIfsc = input.Bank.Ifsc,
            };
        }

        var created = await refunds.CreateAsync(write with
        {
            IdempotencyKey = input.IdempotencyKey,
            OrderId = input.OrderId,
            OrderNumber = input.OrderNumber,
            UserId = input.UserId,
            Amount = input.Amount,
            Reason = input.Reason,
            RefType = input.RefType,
            RefId = input.RefId,
            CreatedBy = input.CreatedBy,
            ReverseShippingCost = input.ReverseShippingCost,
            CustomerReturnShippingDeduction = input.CustomerReturnShippingDeduction,
        }, cancellationToken);
        if (created.IsNew)
            logger.LogInformation("Refund {RefundId} of {Amount} created for order {OrderNumber} ({RefType}).", created.Id, input.Amount,
                input.OrderNumber, input.RefType);
        return created.Id;
    }

    public async Task ProcessSafelyAsync(long refundId, CancellationToken cancellationToken = default)
    {
        try
        {
            await ProcessAsync(refundId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Refund {RefundId} could not be processed now; the background job will retry.", refundId);
        }
    }

    // ---------------------------------------------------------------- Gateway processing

    private async Task<bool> ProcessAsync(long refundId, CancellationToken cancellationToken)
    {
        var r = await refunds.GetAsync(refundId, null, cancellationToken);
        if (r is null || r.Method != RefundMethod.Source || r.Status is RefundStatus.Completed or RefundStatus.Cancelled) return false;
        if (r.GatewayPaymentId is null) return false;
        if (!string.Equals(r.Gateway, gateway.Name, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Refund {RefundNumber} was paid through {Gateway} but the active gateway is {Active}; skipped.", r.RefundNumber, r.Gateway,
                gateway.Name);
            return false;
        }

        GatewayRefund? result;
        try
        {
            result = r.Status == RefundStatus.Processing && r.GatewayRefundId is not null
                ? await gateway.GetRefundAsync(r.GatewayPaymentId, r.GatewayRefundId, cancellationToken)
                : await gateway.RefundAsync(r.GatewayPaymentId, CheckoutService.ToPaise(r.Amount), r.RefundNumber, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var message = ex is BusinessException b ? b.Error.Message : "The payment gateway could not be reached.";
            await refunds.SetStatusAsync(r.Id, RefundStatus.Failed, gatewayRefundId: null, lastError: message, countAttempt: true,
                cancellationToken: cancellationToken);
            logger.LogWarning(ex, "Refund {RefundNumber} failed (attempt {Attempt}).", r.RefundNumber, r.Attempts + 1);
            return false;
        }

        if (result is null) return false;
        return await ApplyGatewayResultAsync(r, result, countAttempt: r.Status != RefundStatus.Processing, cancellationToken);
    }

    private async Task<bool> ApplyGatewayResultAsync(RefundRecord r, GatewayRefund result, bool countAttempt, CancellationToken cancellationToken)
    {
        switch (result.Status)
        {
            case "processed":
                return await CompleteAsync(r, result.RefundId, null, null, cancellationToken);
            case "failed":
                await refunds.SetStatusAsync(r.Id, RefundStatus.Failed, gatewayRefundId: result.RefundId, lastError: "The gateway reported the refund as failed.",
                    countAttempt: countAttempt, cancellationToken: cancellationToken);
                return false;
            default:
                await refunds.SetStatusAsync(r.Id, RefundStatus.Processing, gatewayRefundId: result.RefundId, countAttempt: countAttempt,
                    cancellationToken: cancellationToken);
                return false;
        }
    }

    /// <summary>Completes the refund, records it on the order and tells the buyer: once, in one unit of work.</summary>
    private async Task<bool> CompleteAsync(RefundRecord r, string? gatewayRefundId, string? utr, long? byUserId, CancellationToken cancellationToken)
    {
        var buyer = await users.GetAuthByIdAsync(r.UserId, cancellationToken);

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var change = await refunds.SetStatusAsync(r.Id, RefundStatus.Completed, gatewayRefundId: gatewayRefundId, utrNumber: utr, byUserId: byUserId,
                cancellationToken: cancellationToken);
            if (change.BecameCompleted)
            {
                if (r.OrderId is { } orderId) await fulfilment.AddRefundAsync(orderId, r.Amount, cancellationToken);

                var where = r.Method == RefundMethod.Source
                    ? "It will reach your original payment method in 5-7 working days."
                    : $"It has been sent to your bank account ending {r.BankAccountLast4} (UTR {utr}).";
                var forOrder = r.OrderNumber is null ? "" : $" for order {r.OrderNumber}";
                if (buyer is not null)
                    await outbox.EnqueueNoticeAsync(Notices.Make(TemplateCodes.RefundProcessed, r.UserId, buyer.User.MobileE164, buyer.User.Email, null,
                        r.OrderNumber is null ? "/orders" : Notices.OrderLink(r.OrderNumber),
                        ("refundNumber", r.RefundNumber),
                        ("amount", Notices.Rupees(r.Amount)),
                        ("orderNumber", r.OrderNumber),
                        ("forOrder", forOrder),
                        ("whereText", where)), cancellationToken);
            }
            await unitOfWork.CommitAsync(cancellationToken);

            if (change.BecameCompleted) logger.LogInformation("Refund {RefundNumber} of {Amount} completed.", r.RefundNumber, r.Amount);
            return change.BecameCompleted;
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<int> ProcessDueAsync(CancellationToken cancellationToken = default)
    {
        var due = await refunds.ListDueAsync(_options.RefundMaxAttempts, _options.RefundRetryAfterSeconds, _options.RefundCheckAfterMinutes, 25,
            cancellationToken);
        var completed = 0;
        foreach (var id in due)
        {
            try
            {
                if (await ProcessAsync(id, cancellationToken)) completed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Refund {RefundId} processing failed; will retry.", id);
            }
        }
        return completed;
    }

    public async Task<string> HandleGatewayRefundAsync(GatewayRefund refund, CancellationToken cancellationToken = default)
    {
        var r = await refunds.GetAsync(null, refund.RefundId, cancellationToken);
        if (r is null && refund.Receipt is { Length: > 2 } receipt && receipt.StartsWith("RF", StringComparison.Ordinal)
            && long.TryParse(receipt[2..], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            r = await refunds.GetAsync(id, null, cancellationToken);
        if (r is null) return $"ignored: unknown refund {refund.RefundId}";

        await ApplyGatewayResultAsync(r, refund, countAttempt: false, cancellationToken);
        return $"refund {r.RefundNumber}: {refund.Status}";
    }

    // ---------------------------------------------------------------- Admin

    public async Task<PagedResult<RefundResponse>> ListAsync(RefundListQuery query, CancellationToken cancellationToken = default)
    {
        var page = await refunds.ListAsync(null, null, query.Status, query.Method, query.Search, query, cancellationToken);
        return new PagedResult<RefundResponse>(page.Items.Select(Map).ToList(), page.TotalCount, page.PageNumber, page.PageSize);
    }

    public async Task<Result<RefundResponse>> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        var r = await refunds.GetAsync(id, null, cancellationToken);
        return r is null ? NotFound : Map(r);
    }

    public async Task<Result<RefundBankDetailsResponse>> GetBankDetailsAsync(long id, long adminUserId, CancellationToken cancellationToken = default)
    {
        var r = await refunds.GetAsync(id, null, cancellationToken);
        if (r is null) return NotFound;
        if (r.Method != RefundMethod.BankTransfer || r.BankAccountEncrypted is null)
            return Error.Validation("Payments.NotBankTransfer", "This refund goes back to the original payment, not to a bank account.");

        logger.LogInformation("Admin {AdminUserId} viewed the bank details of refund {RefundNumber}.", adminUserId, r.RefundNumber);
        return new RefundBankDetailsResponse
        {
            RefundNumber = r.RefundNumber,
            Amount = r.Amount,
            HolderName = r.BankHolderName ?? string.Empty,
            AccountNumber = protector.Unprotect(r.BankAccountEncrypted),
            Ifsc = r.BankIfsc ?? string.Empty,
        };
    }

    public async Task<Result<RefundResponse>> MarkPaidAsync(long id, MarkRefundPaidRequest request, long adminUserId, CancellationToken cancellationToken = default)
    {
        var r = await refunds.GetAsync(id, null, cancellationToken);
        if (r is null) return NotFound;
        if (r.Method != RefundMethod.BankTransfer)
            return Error.Validation("Payments.NotBankTransfer", "Gateway refunds are completed by the payment gateway.");
        if (r.Status == RefundStatus.Completed) return Error.Conflict("Payments.RefundCompleted", "This refund is already completed.");

        var utr = request.UtrNumber.Trim().ToUpperInvariant();
        await CompleteAsync(r, null, utr, adminUserId, cancellationToken);
        logger.LogInformation("Admin {AdminUserId} marked refund {RefundNumber} paid (UTR {Utr}).", adminUserId, r.RefundNumber, utr);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<Result<RefundResponse>> RetryAsync(long id, long adminUserId, CancellationToken cancellationToken = default)
    {
        var r = await refunds.GetAsync(id, null, cancellationToken);
        if (r is null) return NotFound;
        if (r.Method != RefundMethod.Source) return Error.Validation("Payments.NotGatewayRefund", "Only gateway refunds can be retried.");
        if (r.Status is not (RefundStatus.Failed or RefundStatus.Pending or RefundStatus.Processing))
            return Error.Conflict("Payments.RefundStatus", "This refund cannot be retried.");

        logger.LogInformation("Admin {AdminUserId} retried refund {RefundNumber}.", adminUserId, r.RefundNumber);
        await ProcessSafelyAsync(id, cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<IReadOnlyList<PaidNotPlacedResponse>> ListPaidNotPlacedAsync(CancellationToken cancellationToken = default) =>
        (await refunds.ListPaidNotPlacedAsync(100, cancellationToken)).Select(p => new PaidNotPlacedResponse
        {
            IntentId = p.IntentId,
            Gateway = p.Gateway,
            GatewayOrderId = p.GatewayOrderId,
            GatewayPaymentId = p.GatewayPaymentId,
            PaymentMethodName = p.PaymentMethodName,
            Amount = p.Amount,
            Problem = p.LastError,
            CreatedAt = p.CreatedAt,
            RefundNumber = p.RefundNumber,
            RefundStatus = p.RefundStatus,
        }).ToList();

    public async Task<Result<RefundResponse>> RefundPaidNotPlacedAsync(Guid intentId, long adminUserId, CancellationToken cancellationToken = default)
    {
        var data = await payments.GetAsync(intentId, null, null, null, null, cancellationToken);
        if (data is null) return Error.NotFound("Payments.IntentNotFound", "Payment not found.");
        if (data.Intent.Status != PaymentIntentStatus.PaidNotPlaced)
            return Error.Conflict("Payments.NotStuck", "Only payments that were captured without an order can be refunded here.");
        var captured = data.Transactions.FirstOrDefault(t => t.Status == PaymentTransactionStatus.Captured);
        if (captured is null) return Error.Conflict("Payments.PaymentNotFound", "No captured payment was found for this intent.");

        var created = await refunds.CreateAsync(new RefundWrite
        {
            IdempotencyKey = $"intent:{data.Intent.Id}",
            UserId = data.Intent.UserId,
            PaymentIntentId = data.Intent.Id,
            Gateway = data.Intent.Gateway,
            GatewayPaymentId = captured.GatewayPaymentId,
            Method = RefundMethod.Source,
            Amount = captured.Amount,
            Reason = "Payment received but the order could not be placed",
            RefType = "PaidNotPlaced",
            RefId = data.Intent.Id,
            CreatedBy = adminUserId,
        }, cancellationToken);
        await ProcessSafelyAsync(created.Id, cancellationToken);
        return await GetAsync(created.Id, cancellationToken);
    }

    internal static RefundResponse Map(RefundRecord r) => new()
    {
        Id = r.Id,
        RefundNumber = r.RefundNumber,
        OrderNumber = r.OrderNumber,
        Method = r.Method,
        Amount = r.Amount,
        Reason = r.Reason,
        RefType = r.RefType,
        Status = r.Status,
        Gateway = r.Gateway,
        GatewayPaymentId = r.GatewayPaymentId,
        GatewayRefundId = r.GatewayRefundId,
        BankHolderName = r.BankHolderName,
        BankAccountLast4 = r.BankAccountLast4,
        BankIfsc = r.BankIfsc,
        UtrNumber = r.UtrNumber,
        Attempts = r.Attempts,
        LastError = r.LastError,
        CreatedAt = r.CreatedAt,
        ProcessedAt = r.ProcessedAt,
        CompletedAt = r.CompletedAt,
    };
}
