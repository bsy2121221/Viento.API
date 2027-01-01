using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Common;
using Viento.Models.Sellers;
using Viento.Services.Fulfilment;
using Viento.Services.Infrastructure.Storage;
using Viento.Services.People;

namespace Viento.Services.Sellers;

/// <summary>Admin seller queue: list, open, review documents and move applications through the review states.</summary>
public interface ISellerReviewService
{
    Task<PagedResult<SellerListItemResponse>> ListAsync(SellerListQuery query, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<SellerStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> GetAsync(long sellerId, CancellationToken cancellationToken = default);
    Task<Result<FileDownload>> GetDocumentFileAsync(long sellerId, long documentId, CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> ReviewDocumentAsync(long sellerId, long documentId, ReviewDocumentRequest request, long adminUserId,
        CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> ApplyAsync(long sellerId, SellerReviewAction action, SellerReviewRequest request, long adminUserId,
        CancellationToken cancellationToken = default);
}

internal sealed class SellerReviewService(
    ISellerRepository sellers,
    IOutboxRepository outbox,
    IUnitOfWork unitOfWork,
    IFileStorage storage,
    ISellerPickupService pickups,
    IOptions<SellerOptions> options,
    ILogger<SellerReviewService> logger) : ISellerReviewService
{
    private static readonly Error NotFound = Error.NotFound("Sellers.NotFound", "Seller not found.");

    public async Task<PagedResult<SellerListItemResponse>> ListAsync(SellerListQuery query, CancellationToken cancellationToken = default)
    {
        var page = await sellers.ListAsync(query, cancellationToken);
        var items = page.Items.Select(r => new SellerListItemResponse
        {
            Id = r.Id,
            SellerCode = r.SellerCode,
            StoreName = r.StoreName,
            Slug = r.Slug,
            LogoUrl = r.LogoUrl,
            Status = r.Status,
            IsOfficialStore = r.IsOfficialStore,
            OwnerName = r.OwnerName,
            OwnerMobile = PhoneNumber.TryParse(r.OwnerMobile, out var m) ? m.National : r.OwnerMobile,
            LegalName = r.LegalName,
            Gstin = r.Gstin,
            City = r.City,
            StateName = r.StateName,
            CompletedSteps = r.CompletedSteps,
            TotalSteps = SellerApplicationMapper.TotalSteps,
            CreatedAt = r.CreatedAt,
            SubmittedAt = r.SubmittedAt,
            ApprovedAt = r.ApprovedAt,
        }).ToList();
        return new PagedResult<SellerListItemResponse>(items, page.TotalCount, page.PageNumber, page.PageSize);
    }

    public async Task<IReadOnlyDictionary<SellerStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default) =>
        (await sellers.GetStatusCountsAsync(cancellationToken)).ToDictionary(c => c.Status, c => c.Count);

    public async Task<Result<SellerApplicationResponse>> GetAsync(long sellerId, CancellationToken cancellationToken = default)
    {
        var data = await sellers.GetOnboardingAsync(sellerId, cancellationToken);
        return data is null ? NotFound : SellerApplicationMapper.Map(data, options.Value.TermsVersion, forAdmin: true);
    }

    public Task<Result<FileDownload>> GetDocumentFileAsync(long sellerId, long documentId, CancellationToken cancellationToken = default) =>
        SellerFiles.OpenAsync(sellers, storage, sellerId, documentId, cancellationToken);

    public async Task<Result<SellerApplicationResponse>> ReviewDocumentAsync(long sellerId, long documentId, ReviewDocumentRequest request,
        long adminUserId, CancellationToken cancellationToken = default)
    {
        await sellers.ReviewDocumentAsync(sellerId, documentId, request.Approve ? DocumentStatus.Approved : DocumentStatus.Rejected,
            request.Note?.Trim(), adminUserId, cancellationToken);
        return await GetAsync(sellerId, cancellationToken);
    }

    public async Task<Result<SellerApplicationResponse>> ApplyAsync(long sellerId, SellerReviewAction action, SellerReviewRequest request,
        long adminUserId, CancellationToken cancellationToken = default)
    {
        var target = action switch
        {
            SellerReviewAction.StartReview => SellerStatus.UnderReview,
            SellerReviewAction.RequestChanges => SellerStatus.ActionRequired,
            SellerReviewAction.Approve => SellerStatus.Approved,
            SellerReviewAction.Reject => SellerStatus.Rejected,
            SellerReviewAction.Suspend => SellerStatus.Suspended,
            SellerReviewAction.Reinstate => SellerStatus.Approved,
            _ => (SellerStatus?)null,
        };
        if (target is null) return Error.Validation("Sellers.InvalidAction", "Unknown review action.");

        var current = await sellers.GetByIdAsync(sellerId, cancellationToken);
        if (current is null) return NotFound;

        // Approve and reinstate both end in Approved; keep them apart so "approve" cannot silently undo a suspension.
        if (action == SellerReviewAction.Reinstate && current.Status != SellerStatus.Suspended)
            return Error.Conflict("Sellers.InvalidTransition", "Only a suspended seller can be reinstated.");
        if (action == SellerReviewAction.Approve && current.Status == SellerStatus.Suspended)
            return Error.Conflict("Sellers.InvalidTransition", "This seller is suspended. Use reinstate instead.");

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();

        // Only with Shipping:Shiprocket:FailApprovalIfPickupSyncFails = true: Shiprocket must accept the pickup address first.
        if (target == SellerStatus.Approved && current.Status is SellerStatus.Submitted or SellerStatus.UnderReview or SellerStatus.Suspended)
        {
            var registered = await pickups.RegisterBeforeApprovalAsync(sellerId, adminUserId, cancellationToken);
            if (registered.IsFailure) return registered.Error;
        }

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var change = await sellers.ChangeStatusAsync(sellerId, target.Value, reason, adminUserId, RowVersion.Decode(request.RowVersion),
                cancellationToken);
            await outbox.EnqueueStatusChangedAsync(new SellerStatusChangedEvent(
                sellerId, change.SellerCode, change.StoreName, change.FromStatus, change.ToStatus, reason,
                change.OwnerMobile, change.OwnerFirstName, change.OwnerEmail), cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            logger.LogInformation("Admin {AdminId} moved seller {SellerCode} from {From} to {To}.",
                adminUserId, change.SellerCode, change.FromStatus, change.ToStatus);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        // The seller's own courier pickup location (Meesho-like). Never fails the approval: errors are retried in the background.
        if (target == SellerStatus.Approved) await pickups.OnApprovedAsync(sellerId, adminUserId, cancellationToken);

        return await GetAsync(sellerId, cancellationToken);
    }
}

/// <summary>Requirement behind <see cref="Policies.ApprovedSeller"/>.</summary>
public sealed class ApprovedSellerRequirement : IAuthorizationRequirement;

/// <summary>
/// Succeeds only when the signed-in user owns a seller account that is Approved in the database right now, so a
/// seller suspended a minute ago is blocked even though their access token still says "Seller".
/// </summary>
internal sealed class ApprovedSellerHandler(ICurrentUser currentUser, ISellerRepository sellers)
    : AuthorizationHandler<ApprovedSellerRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, ApprovedSellerRequirement requirement)
    {
        if (currentUser.UserId is not { } userId || !currentUser.IsInRole(Roles.Seller)) return;

        var seller = await sellers.GetByOwnerAsync(userId);
        if (seller?.Status == SellerStatus.Approved) context.Succeed(requirement);
    }
}
