using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Payments;
using Viento.Services.Commerce;

namespace Viento.API.Controllers.V1;

/// <summary>
/// Online payments. The order is confirmed only by the gateway: its signed webhook, or a server-side status check.
/// Razorpay dashboard webhook URL: https://{api-host}/api/v1/payments/razorpay/webhook
/// (events: payment.captured, payment.failed, payment.authorized, order.paid).
/// </summary>
[Route(ApiRoutes.V1 + "/payments")]
public sealed class PaymentsController(ICurrentUser currentUser, IPaymentService payments, ILogger<PaymentsController> logger) : ApiControllerBase
{
    private const int MaxWebhookBytes = 256 * 1024;

    /// <summary>Payment status for the waiting screen. Also checks with the gateway if the webhook has not arrived yet.</summary>
    [HttpGet("{intentId:guid}/status")]
    [Authorize(Policy = Policies.Customer)]
    [ProducesResponseType<PaymentStatusResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Status(Guid intentId, CancellationToken cancellationToken) =>
        FromResult(await payments.GetStatusAsync(currentUser.RequiredUserId, intentId, cancellationToken));

    /// <summary>Gateway webhook (razorpay, or simulated in development). Verifies X-Razorpay-Signature; replays are ignored.</summary>
    [HttpPost("{gateway}/webhook")]
    [AllowAnonymous]
    [DisableRateLimiting]
    [RequestSizeLimit(MaxWebhookBytes)]
    [ApiExplorerSettings(IgnoreApi = false)]
    public async Task<IActionResult> Webhook(string gateway, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(cancellationToken);
        var result = await payments.HandleWebhookAsync(gateway, body, Request.Headers["X-Razorpay-Signature"].ToString(),
            Request.Headers["X-Razorpay-Event-Id"].ToString(), cancellationToken);

        if (result.IsFailure)
        {
            logger.LogWarning("Webhook from {Gateway} rejected: {Code}", gateway, result.Error.Code);
            return Problem(result.Error);
        }
        return Ok(new { status = "ok", result = result.Value });
    }

    /// <summary>
    /// Development only (simulated gateway): completes a payment as if the buyer paid. Sends a signed webhook unless
    /// sendWebhook is false (then the status check / reconciliation job places the order). Repeat with the same eventId
    /// to see a replayed webhook being ignored.
    /// </summary>
    [HttpPost("simulated/{intentId:guid}/complete")]
    [DevelopmentOnly]
    [Authorize(Policy = Policies.Customer)]
    [ProducesResponseType<PaymentStatusResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CompleteSimulated(Guid intentId, [FromBody] SimulatedPaymentRequest request, CancellationToken cancellationToken) =>
        FromResult(await payments.SimulateAsync(currentUser.RequiredUserId, intentId, request, cancellationToken));
}
