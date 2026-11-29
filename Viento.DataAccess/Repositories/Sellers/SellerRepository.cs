using Dapper;
using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Common;
using Viento.Models.Sellers;

namespace Viento.DataAccess.Repositories.Sellers;

internal sealed class SellerRepository(IStoredProcedureExecutor sp) : ISellerRepository
{
    private const string Get = "[sellers].[usp_Seller_Get]";

    public async Task<SellerCreateResult> CreateAsync(long ownerUserId, long personId, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<SellerCreateResult>("[sellers].[usp_Seller_Create]",
            new { OwnerUserId = ownerUserId, PersonId = personId }, cancellationToken))!;

    public Task<SellerSummaryRecord?> GetByOwnerAsync(long ownerUserId, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<SellerSummaryRecord>(Get, new { OwnerUserId = ownerUserId }, cancellationToken);

    public Task<SellerSummaryRecord?> GetByIdAsync(long sellerId, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<SellerSummaryRecord>(Get, new { SellerId = sellerId }, cancellationToken);

    public Task<SellerOnboardingData?> GetOnboardingAsync(long sellerId, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[sellers].[usp_Seller_GetOnboarding]", new { SellerId = sellerId }, async grid =>
        {
            var seller = await grid.ReadSingleOrDefaultAsync<SellerOnboardingRecord>();
            var business = await grid.ReadSingleOrDefaultAsync<SellerBusinessRecord>();
            var addresses = (await grid.ReadAsync<SellerAddressRecord>()).AsList();
            var bank = await grid.ReadSingleOrDefaultAsync<SellerBankRecord>();
            var documents = (await grid.ReadAsync<SellerDocumentRecord>()).AsList();
            var steps = (await grid.ReadAsync<SellerStepRecord>()).AsList();
            var categories = (await grid.ReadAsync<string>()).AsList();
            var agreement = await grid.ReadSingleOrDefaultAsync<SellerAgreementRecord>();
            var history = (await grid.ReadAsync<SellerHistoryRecord>()).AsList();
            return seller is null
                ? null
                : new SellerOnboardingData(seller, business, addresses, bank, documents, steps, categories, agreement, history);
        }, cancellationToken);

    public Task CompletePersonalAsync(long sellerId, long updatedBy, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[sellers].[usp_SellerPersonal_Complete]", new { SellerId = sellerId, UpdatedBy = updatedBy }, cancellationToken);

    public Task SaveBusinessAsync(long sellerId, SellerBusinessWrite values, long updatedBy, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[sellers].[usp_SellerBusiness_Save]", new
        {
            SellerId = sellerId,
            BusinessType = (byte)values.BusinessType,
            values.LegalName,
            values.Gstin,
            values.Pan,
            values.EnrolmentId,
            UpdatedBy = updatedBy,
        }, cancellationToken);

    public Task SetAddressAsync(long sellerId, SellerAddressType type, long addressId, string contactName, string contactMobileE164,
        long updatedBy, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[sellers].[usp_SellerAddress_Set]", new
        {
            SellerId = sellerId,
            Type = (byte)type,
            AddressId = addressId,
            ContactName = contactName,
            ContactMobile = contactMobileE164,
            UpdatedBy = updatedBy,
        }, cancellationToken);

    public Task RemoveAddressAsync(long sellerId, SellerAddressType type, long updatedBy, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[sellers].[usp_SellerAddress_Remove]",
            new { SellerId = sellerId, Type = (byte)type, UpdatedBy = updatedBy }, cancellationToken);

    public Task SaveBankAsync(long sellerId, SellerBankWrite values, long updatedBy, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[sellers].[usp_SellerBank_Save]", new
        {
            SellerId = sellerId,
            values.HolderName,
            values.AccountNoEncrypted,
            values.AccountNoLast4,
            values.AccountNoHash,
            values.Ifsc,
            values.BankName,
            AccountType = (byte)values.AccountType,
            UpdatedBy = updatedBy,
        }, cancellationToken);

    public Task SaveStoreAsync(long sellerId, SellerStoreWrite values, long updatedBy, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[sellers].[usp_SellerStore_Save]", new
        {
            SellerId = sellerId,
            values.StoreName,
            values.Slug,
            values.Description,
            values.SupportEmail,
            SupportPhone = values.SupportPhoneE164,
            CategorySlugs = string.Join(',', values.CategorySlugs),
            UpdatedBy = updatedBy,
        }, cancellationToken);

    public Task<string?> SetLogoAsync(long sellerId, string? logoUrl, long updatedBy, CancellationToken cancellationToken = default) =>
        sp.ExecuteScalarAsync<string?>("[sellers].[usp_SellerStore_SetLogo]",
            new { SellerId = sellerId, LogoUrl = logoUrl, UpdatedBy = updatedBy }, cancellationToken);

    public async Task<SellerDocumentRecord> AddDocumentAsync(long sellerId, SellerDocumentWrite values, long createdBy,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<SellerDocumentRecord>("[sellers].[usp_SellerDocument_Add]", new
        {
            SellerId = sellerId,
            DocType = (byte)values.DocType,
            values.FileKey,
            values.FileName,
            values.ContentType,
            values.SizeBytes,
            CreatedBy = createdBy,
        }, cancellationToken))!;

    public Task DeleteDocumentAsync(long sellerId, long documentId, long updatedBy, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[sellers].[usp_SellerDocument_Delete]",
            new { SellerId = sellerId, DocumentId = documentId, UpdatedBy = updatedBy }, cancellationToken);

    public Task<SellerDocumentFileRecord?> GetDocumentAsync(long sellerId, long documentId, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<SellerDocumentFileRecord>("[sellers].[usp_SellerDocument_Get]",
            new { SellerId = sellerId, DocumentId = documentId }, cancellationToken);

    public Task AcceptAgreementAsync(long sellerId, string termsVersion, long acceptedBy, string? ipHash, string? userAgent,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[sellers].[usp_SellerAgreement_Accept]", new
        {
            SellerId = sellerId,
            TermsVersion = termsVersion,
            AcceptedBy = acceptedBy,
            IpHash = ipHash,
            UserAgent = userAgent,
        }, cancellationToken);

    public async Task<SellerSubmitResult> SubmitAsync(long sellerId, long userId, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<SellerSubmitResult>("[sellers].[usp_Seller_Submit]",
            new { SellerId = sellerId, UserId = userId }, cancellationToken))!;

    public async Task<bool> IsSlugAvailableAsync(string slug, long? sellerId, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<bool>("[sellers].[usp_Seller_IsSlugAvailable]", new { Slug = slug, SellerId = sellerId }, cancellationToken);

    public Task<PagedResult<SellerListRecord>> ListAsync(SellerListQuery query, CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<SellerListRecord>("[sellers].[usp_Seller_List]", new
        {
            Status = (byte?)query.Status,
            query.Search,
            query.PageNumber,
            query.PageSize,
            query.SortBy,
            query.SortDir,
        }, query, cancellationToken);

    public Task<IReadOnlyList<SellerStatusCount>> GetStatusCountsAsync(CancellationToken cancellationToken = default) =>
        sp.QueryAsync<SellerStatusCount>("[sellers].[usp_Seller_StatusCounts]", cancellationToken: cancellationToken);

    public async Task<SellerStatusChangeRecord> ChangeStatusAsync(long sellerId, SellerStatus toStatus, string? reason, long byUserId,
        byte[]? rowVersion, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<SellerStatusChangeRecord>("[sellers].[usp_Seller_ChangeStatus]", new
        {
            SellerId = sellerId,
            ToStatus = (byte)toStatus,
            Reason = reason,
            ByUserId = byUserId,
            RowVer = rowVersion,
        }, cancellationToken))!;

    public Task ReviewDocumentAsync(long sellerId, long documentId, DocumentStatus status, string? note, long reviewedBy,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[sellers].[usp_SellerDocument_Review]", new
        {
            SellerId = sellerId,
            DocumentId = documentId,
            Status = (byte)status,
            Note = note,
            ReviewedBy = reviewedBy,
        }, cancellationToken);
}
