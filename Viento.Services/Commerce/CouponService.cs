using System.Text.RegularExpressions;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Common;
using Viento.Models.Promotions;
using Viento.Services.Catalog;
using Viento.Services.People;

namespace Viento.Services.Commerce;

/// <summary>
/// Coupons: admin management (platform and seller funded), the approved seller's own coupons, and the public offers
/// list. The seller is always resolved from the signed-in user; another seller's coupon is reported as not found.
/// </summary>
public interface ICouponService
{
    Task<Result<PagedResult<CouponResponse>>> ListAsync(CouponListQuery query, CancellationToken cancellationToken = default);
    Task<Result<CouponResponse>> GetAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<CouponResponse>> CreateAsync(long adminUserId, SaveCouponRequest request, CancellationToken cancellationToken = default);
    Task<Result<CouponResponse>> UpdateAsync(long adminUserId, int id, SaveCouponRequest request, CancellationToken cancellationToken = default);

    Task<Result<PagedResult<CouponResponse>>> ListForSellerAsync(long userId, CouponListQuery query, CancellationToken cancellationToken = default);
    Task<Result<CouponResponse>> GetForSellerAsync(long userId, int id, CancellationToken cancellationToken = default);
    Task<Result<CouponResponse>> CreateForSellerAsync(long userId, SaveCouponRequest request, CancellationToken cancellationToken = default);
    Task<Result<CouponResponse>> UpdateForSellerAsync(long userId, int id, SaveCouponRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PublicCouponResponse>> ListPublicAsync(CancellationToken cancellationToken = default);
}

/// <summary>Loads a coupon by code, ready for the pricing engine.</summary>
internal interface ICouponLoader
{
    Task<PricingCoupon?> LoadAsync(string? code, long? userId, CancellationToken cancellationToken = default);
}

internal sealed partial class CouponService(
    ICouponRepository coupons,
    ISellerRepository sellers,
    ICategoryCache categories) : ICouponService, ICouponLoader
{
    private static readonly Error NotFound = Error.NotFound("Promotions.CouponNotFound", "Coupon not found.");
    private static readonly Error SellerNotApproved =
        Error.Forbidden("Promotions.SellerNotApproved", "Your seller account must be approved before you can create coupons.");

    // ---------------------------------------------------------------- Admin

    public async Task<Result<PagedResult<CouponResponse>>> ListAsync(CouponListQuery query, CancellationToken cancellationToken = default)
    {
        var page = await coupons.ListAsync(query.SellerId, query.Search, NormaliseState(query.State), query, cancellationToken);
        return Map(page);
    }

    public async Task<Result<CouponResponse>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var data = await coupons.GetAsync(id, null, null, null, cancellationToken);
        return data is null ? NotFound : ToResponse(data);
    }

    public Task<Result<CouponResponse>> CreateAsync(long adminUserId, SaveCouponRequest request, CancellationToken cancellationToken = default) =>
        SaveAsync(null, request, null, adminUserId, cancellationToken);

    public Task<Result<CouponResponse>> UpdateAsync(long adminUserId, int id, SaveCouponRequest request, CancellationToken cancellationToken = default) =>
        SaveAsync(id, request, null, adminUserId, cancellationToken);

    // ---------------------------------------------------------------- Seller

    public async Task<Result<PagedResult<CouponResponse>>> ListForSellerAsync(long userId, CouponListQuery query, CancellationToken cancellationToken = default)
    {
        var sellerId = await SellerIdAsync(userId, cancellationToken);
        if (sellerId is null) return SellerNotApproved;
        return Map(await coupons.ListAsync(sellerId, query.Search, NormaliseState(query.State), query, cancellationToken));
    }

    public async Task<Result<CouponResponse>> GetForSellerAsync(long userId, int id, CancellationToken cancellationToken = default)
    {
        var sellerId = await SellerIdAsync(userId, cancellationToken);
        if (sellerId is null) return SellerNotApproved;
        var data = await coupons.GetAsync(id, null, sellerId, null, cancellationToken);
        return data is null ? NotFound : ToResponse(data);
    }

    public async Task<Result<CouponResponse>> CreateForSellerAsync(long userId, SaveCouponRequest request, CancellationToken cancellationToken = default)
    {
        var sellerId = await SellerIdAsync(userId, cancellationToken);
        if (sellerId is null) return SellerNotApproved;
        return await SaveAsync(null, request, sellerId, userId, cancellationToken);
    }

    public async Task<Result<CouponResponse>> UpdateForSellerAsync(long userId, int id, SaveCouponRequest request, CancellationToken cancellationToken = default)
    {
        var sellerId = await SellerIdAsync(userId, cancellationToken);
        if (sellerId is null) return SellerNotApproved;
        return await SaveAsync(id, request, sellerId, userId, cancellationToken);
    }

    // ---------------------------------------------------------------- Public

    public async Task<IReadOnlyList<PublicCouponResponse>> ListPublicAsync(CancellationToken cancellationToken = default) =>
        (await coupons.ListPublicAsync(20, cancellationToken)).Select(c => new PublicCouponResponse
        {
            Code = c.Code,
            Title = c.Title,
            Description = c.Description,
            Type = c.Type,
            Summary = PricingEngine.Summary(c.Type, c.Value, c.MaxDiscount, c.MinOrderValue),
            MinOrderValue = c.MinOrderValue,
            EndsAt = c.EndsAt,
            SellerName = c.FundedBy == CouponFunding.Seller ? c.SellerName : null,
        }).ToList();

    public async Task<PricingCoupon?> LoadAsync(string? code, long? userId, CancellationToken cancellationToken = default)
    {
        var normalised = NormaliseCode(code);
        if (normalised is null) return null;
        var data = await coupons.GetAsync(null, normalised, null, userId, cancellationToken);
        if (data is null) return null;
        return new PricingCoupon(data, await ExpandCategoriesAsync(data.CategoryIds, cancellationToken));
    }

    // ---------------------------------------------------------------- Helpers

    private async Task<Result<CouponResponse>> SaveAsync(int? id, SaveCouponRequest r, long? ownerSellerId, long userId,
        CancellationToken cancellationToken)
    {
        var code = NormaliseCode(r.Code);
        if (code is null || !CodeRegex().IsMatch(code))
            return Error.Validation("Promotions.InvalidCode", "Use 3 to 30 letters, digits, hyphens or underscores for the code.");

        switch (r.Type)
        {
            case CouponType.Flat when r.Value <= 0:
                return Error.Validation("Promotions.InvalidValue", "Enter the amount off in rupees.");
            case CouponType.Percent when r.Value is <= 0 or > 90:
                return Error.Validation("Promotions.InvalidValue", "The percentage must be between 1 and 90.");
            case CouponType.Flat or CouponType.Percent or CouponType.FreeShipping:
                break;
            default:
                return Error.Validation("Promotions.InvalidType", "Choose flat, percent or free delivery.");
        }

        var funding = ownerSellerId is not null ? CouponFunding.Seller : r.FundedBy;
        var sellerId = ownerSellerId ?? (funding == CouponFunding.Seller ? r.SellerId : null);
        if (funding == CouponFunding.Seller && sellerId is null)
            return Error.Validation("Promotions.SellerRequired", "Choose the seller who funds this coupon.");

        var startsAt = r.StartsAt is { } s ? DateTime.SpecifyKind(s.ToUniversalTime(), DateTimeKind.Utc) : DateTime.UtcNow;
        var endsAt = r.EndsAt is { } e ? DateTime.SpecifyKind(e.ToUniversalTime(), DateTimeKind.Utc) : (DateTime?)null;
        if (endsAt is not null && endsAt <= startsAt)
            return Error.Validation("Promotions.InvalidDates", "The end date must be after the start date.");

        var write = new CouponWrite(
            id,
            code,
            r.Title.Trim(),
            string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim(),
            r.Type,
            r.Type == CouponType.FreeShipping ? 0 : PricingEngine.Round(r.Value),
            r.Type == CouponType.Percent ? r.MaxDiscount : null,
            PricingEngine.Round(r.MinOrderValue),
            startsAt,
            endsAt,
            r.TotalLimit,
            r.PerUserLimit,
            funding,
            sellerId,
            r.IsPublic,
            r.IsActive,
            (r.CategoryIds ?? []).Where(x => x > 0).Distinct().ToList(),
            (r.ProductIds ?? []).Where(x => x > 0).Distinct().ToList(),
            ownerSellerId is not null || funding == CouponFunding.Seller ? [] : (r.SellerIds ?? []).Where(x => x > 0).Distinct().ToList(),
            RowVersion.Decode(r.RowVersion));

        var savedId = await coupons.SaveAsync(write, ownerSellerId, userId, cancellationToken);
        var data = await coupons.GetAsync(savedId, null, ownerSellerId, null, cancellationToken);
        return data is null ? NotFound : ToResponse(data);
    }

    private async Task<long?> SellerIdAsync(long userId, CancellationToken cancellationToken)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        return seller is { Status: Viento.Models.Sellers.SellerStatus.Approved } ? seller.Id : null;
    }

    /// <summary>Scope categories plus all their sub-categories.</summary>
    private async Task<IReadOnlySet<int>> ExpandCategoriesAsync(IReadOnlyList<int> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0) return new HashSet<int>();
        var all = await categories.GetAsync(includeInactive: true, cancellationToken);
        var result = new HashSet<int>(ids);
        bool added;
        do
        {
            added = false;
            foreach (var c in all)
                if (c.ParentId is { } parent && result.Contains(parent) && result.Add(c.Id)) added = true;
        }
        while (added);
        return result;
    }

    internal static string? NormaliseCode(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();

    private static string? NormaliseState(string? state) =>
        state?.Trim().ToLowerInvariant() is "live" or "scheduled" or "expired" or "inactive" ? state.Trim().ToLowerInvariant() : null;

    private static PagedResult<CouponResponse> Map(PagedResult<CouponRecord> page) =>
        new(page.Items.Select(c => ToResponse(new CouponData(c, [], [], []), includeScope: false)).ToList(), page.TotalCount, page.PageNumber, page.PageSize);

    private static CouponResponse ToResponse(CouponData data) => ToResponse(data, includeScope: true);

    private static CouponResponse ToResponse(CouponData data, bool includeScope)
    {
        var c = data.Coupon;
        var now = DateTime.UtcNow;
        var state = !c.IsActive ? "inactive"
            : c.EndsAt is { } end && end <= now ? "expired"
            : c.TotalLimit is { } limit && c.UsedCount >= limit ? "exhausted"
            : c.StartsAt > now ? "scheduled"
            : "live";

        return new CouponResponse
        {
            Id = c.Id,
            Code = c.Code,
            Title = c.Title,
            Description = c.Description,
            Type = c.Type,
            Value = c.Value,
            MaxDiscount = c.MaxDiscount,
            MinOrderValue = c.MinOrderValue,
            StartsAt = c.StartsAt,
            EndsAt = c.EndsAt,
            TotalLimit = c.TotalLimit,
            PerUserLimit = c.PerUserLimit,
            UsedCount = c.UsedCount,
            FundedBy = c.FundedBy,
            SellerId = c.SellerId,
            SellerName = c.SellerName,
            IsPublic = c.IsPublic,
            IsActive = c.IsActive,
            State = state,
            Summary = PricingEngine.Summary(c.Type, c.Value, c.MaxDiscount, c.MinOrderValue),
            CategoryIds = includeScope ? data.CategoryIds : null,
            ProductIds = includeScope ? data.ProductIds : null,
            SellerIds = includeScope ? data.SellerIds : null,
            HasScope = includeScope ? data.CategoryIds.Count + data.ProductIds.Count + data.SellerIds.Count > 0 : c.HasScope,
            CreatedAt = c.CreatedAt,
            RowVersion = RowVersion.Encode(c.RowVer),
        };
    }

    [GeneratedRegex("^[A-Z0-9_-]{3,30}$")]
    private static partial Regex CodeRegex();
}
