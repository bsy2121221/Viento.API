using Viento.Models.Common;
using Viento.Models.Sellers;

namespace Viento.DataAccess.IRepositories.Sellers;

/// <summary>
/// sellers schema. Every seller-side method takes the SellerId of the signed-in user (resolved from the token's
/// user id by the service), never an id sent by the client. Business rule failures surface as BusinessException.
/// </summary>
public interface ISellerRepository
{
    /// <summary>Creates the Draft seller for the user, or returns the existing one.</summary>
    Task<SellerCreateResult> CreateAsync(long ownerUserId, long personId, CancellationToken cancellationToken = default);

    Task<SellerSummaryRecord?> GetByOwnerAsync(long ownerUserId, CancellationToken cancellationToken = default);
    Task<SellerSummaryRecord?> GetByIdAsync(long sellerId, CancellationToken cancellationToken = default);
    Task<SellerOnboardingData?> GetOnboardingAsync(long sellerId, CancellationToken cancellationToken = default);

    Task CompletePersonalAsync(long sellerId, long updatedBy, CancellationToken cancellationToken = default);
    Task SaveBusinessAsync(long sellerId, SellerBusinessWrite values, long updatedBy, CancellationToken cancellationToken = default);
    Task SetAddressAsync(long sellerId, SellerAddressType type, long addressId, string contactName, string contactMobileE164, long updatedBy,
        CancellationToken cancellationToken = default);
    Task RemoveAddressAsync(long sellerId, SellerAddressType type, long updatedBy, CancellationToken cancellationToken = default);
    Task SaveBankAsync(long sellerId, SellerBankWrite values, long updatedBy, CancellationToken cancellationToken = default);
    Task SaveStoreAsync(long sellerId, SellerStoreWrite values, long updatedBy, CancellationToken cancellationToken = default);

    /// <summary>Returns the previous logo URL.</summary>
    Task<string?> SetLogoAsync(long sellerId, string? logoUrl, long updatedBy, CancellationToken cancellationToken = default);

    Task<SellerDocumentRecord> AddDocumentAsync(long sellerId, SellerDocumentWrite values, long createdBy, CancellationToken cancellationToken = default);
    Task DeleteDocumentAsync(long sellerId, long documentId, long updatedBy, CancellationToken cancellationToken = default);
    Task<SellerDocumentFileRecord?> GetDocumentAsync(long sellerId, long documentId, CancellationToken cancellationToken = default);

    Task AcceptAgreementAsync(long sellerId, string termsVersion, long acceptedBy, string? ipHash, string? userAgent,
        CancellationToken cancellationToken = default);

    Task<SellerSubmitResult> SubmitAsync(long sellerId, long userId, CancellationToken cancellationToken = default);

    Task<bool> IsSlugAvailableAsync(string slug, long? sellerId, CancellationToken cancellationToken = default);

    // ---- Admin ----

    Task<PagedResult<SellerListRecord>> ListAsync(SellerListQuery query, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SellerStatusCount>> GetStatusCountsAsync(CancellationToken cancellationToken = default);

    Task<SellerStatusChangeRecord> ChangeStatusAsync(long sellerId, SellerStatus toStatus, string? reason, long byUserId, byte[]? rowVersion,
        CancellationToken cancellationToken = default);

    Task ReviewDocumentAsync(long sellerId, long documentId, DocumentStatus status, string? note, long reviewedBy,
        CancellationToken cancellationToken = default);
}
