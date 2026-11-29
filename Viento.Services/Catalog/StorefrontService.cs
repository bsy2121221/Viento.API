using System.Globalization;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.Models.Catalog;
using Viento.Models.Common;

namespace Viento.Services.Catalog;

/// <summary>Public catalogue reads: category tree, search with filters, product page, shops and cart look-ups.</summary>
public interface IStorefrontService
{
    Task<IReadOnlyList<CategoryResponse>> GetCategoriesAsync(CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<CategoryAttributeResponse>>> GetCategoryAttributesAsync(int categoryId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BrandResponse>> GetBrandsAsync(string? search, CancellationToken cancellationToken = default);
    Task<Result<ProductSearchResponse>> SearchAsync(ProductSearchQuery query, CancellationToken cancellationToken = default);
    Task<Result<ProductDetailResponse>> GetProductAsync(string slug, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<VariantLookupResponse>> GetVariantsAsync(IReadOnlyList<long> variantIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PublicSellerResponse>> GetSellersAsync(int top, CancellationToken cancellationToken = default);
    Task<Result<PublicSellerResponse>> GetSellerAsync(string slug, CancellationToken cancellationToken = default);
}

internal sealed class StorefrontService(
    ICategoryCache categories,
    ICatalogMasterRepository masters,
    IProductRepository products,
    IPublicSellerRepository sellers) : IStorefrontService
{
    public const int MaxPageSize = 60;
    public const int MaxVariantLookup = 100;

    private static readonly Error ProductNotFound = Error.NotFound("Catalog.ProductNotFound", "This product is not available.");

    public async Task<IReadOnlyList<CategoryResponse>> GetCategoriesAsync(CancellationToken cancellationToken = default) =>
        (await categories.GetAsync(includeInactive: false, cancellationToken)).Select(c => CatalogMapper.ToCategory(c, admin: false)).ToList();

    public async Task<Result<IReadOnlyList<CategoryAttributeResponse>>> GetCategoryAttributesAsync(int categoryId, CancellationToken cancellationToken = default) =>
        Result.Success(CatalogMapper.ToCategoryAttributes(await masters.GetCategoryAttributesAsync(categoryId, cancellationToken)));

    public async Task<IReadOnlyList<BrandResponse>> GetBrandsAsync(string? search, CancellationToken cancellationToken = default) =>
        (await masters.ListBrandsAsync(includeInactive: false, search, cancellationToken)).Select(b => CatalogMapper.ToBrand(b, admin: false)).ToList();

    public async Task<Result<ProductSearchResponse>> SearchAsync(ProductSearchQuery query, CancellationToken cancellationToken = default)
    {
        var active = await categories.GetAsync(includeInactive: false, cancellationToken);

        CategoryRecord? category = null;
        if (!string.IsNullOrWhiteSpace(query.Category))
        {
            category = active.FirstOrDefault(c => string.Equals(c.Slug, query.Category.Trim(), StringComparison.OrdinalIgnoreCase));
            if (category is null) return Error.NotFound("Catalog.CategoryNotFound", "This category is not available.");
        }

        long? sellerId = null;
        if (!string.IsNullOrWhiteSpace(query.Seller))
        {
            var seller = await sellers.GetBySlugAsync(query.Seller.Trim(), cancellationToken);
            if (seller is null) return Error.NotFound("Catalog.SellerNotFound", "This shop is not available.");
            sellerId = seller.Value.Seller.Id;
        }

        if (query.MinPrice is not null && query.MaxPrice is not null && query.MinPrice > query.MaxPrice)
            return Error.Validation("Catalog.InvalidPriceRange", "The minimum price is higher than the maximum price.");

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);

        var criteria = new ProductSearchCriteria(
            string.IsNullOrWhiteSpace(query.Q) ? null : query.Q.Trim(),
            category?.Id,
            sellerId,
            ParseIds(query.Brands),
            ParseIds(query.Values),
            query.MinPrice,
            query.MaxPrice,
            query.MinDiscount is > 0 ? query.MinDiscount : null,
            query.MinRating is > 0 ? query.MinRating : null,
            query.InStock,
            query.Featured,
            page,
            pageSize,
            query.Sort?.Trim().ToLowerInvariant());

        var data = await products.SearchAsync(criteria, cancellationToken);

        var attributes = data.Attributes
            .GroupBy(a => new { a.AttributeId, a.AttributeCode, a.AttributeName, a.InputType })
            .Select(g => new AttributeFacetResponse
            {
                AttributeId = g.Key.AttributeId,
                Code = g.Key.AttributeCode,
                Name = g.Key.AttributeName,
                InputType = g.Key.InputType,
                Values = g.Select(v => new FacetValueResponse { Id = v.AttributeValueId, Name = v.Value, ColourHex = v.ColourHex, Count = v.Count }).ToList(),
            })
            .ToList();

        var totalPages = (int)Math.Ceiling(data.TotalCount / (double)pageSize);
        return new ProductSearchResponse
        {
            Items = data.Items.Select(CatalogMapper.ToCard).ToList(),
            PageNumber = page,
            PageSize = pageSize,
            TotalCount = data.TotalCount,
            TotalPages = totalPages,
            HasNextPage = page < totalPages,
            Category = category is null ? null : CatalogMapper.ToCategory(category, admin: false),
            Facets = new SearchFacetsResponse
            {
                Categories = data.Categories.Select(c => new FacetValueResponse { Id = c.Id, Name = c.Name, Slug = c.Slug, Count = c.Count }).ToList(),
                Brands = data.Brands.Select(b => new FacetValueResponse { Id = b.Id, Name = b.Name, Slug = b.Slug, Count = b.Count }).ToList(),
                Attributes = attributes,
                MinPrice = data.PriceRange?.MinPrice,
                MaxPrice = data.PriceRange?.MaxPrice,
            },
        };
    }

    public async Task<Result<ProductDetailResponse>> GetProductAsync(string slug, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(slug) || slug.Length > 160) return ProductNotFound;
        var data = await products.GetAsync(null, slug.Trim().ToLowerInvariant(), null, publicOnly: true, cancellationToken);
        if (data is null) return ProductNotFound;
        return CatalogMapper.ToDetail(data, ProductView.Public, await categories.GetAsync(includeInactive: false, cancellationToken));
    }

    public async Task<IReadOnlyList<VariantLookupResponse>> GetVariantsAsync(IReadOnlyList<long> variantIds, CancellationToken cancellationToken = default)
    {
        var ids = variantIds.Where(id => id > 0).Distinct().Take(MaxVariantLookup).ToList();
        if (ids.Count == 0) return [];
        return (await products.GetVariantsAsync(ids, cancellationToken)).Select(v => new VariantLookupResponse
        {
            VariantId = v.VariantId,
            ProductId = v.ProductId,
            ProductCode = v.ProductCode,
            ProductName = v.ProductName,
            ProductSlug = v.ProductSlug,
            Sku = v.Sku,
            VariantText = v.VariantText,
            Mrp = v.Mrp,
            SellingPrice = v.SellingPrice,
            ImageUrl = v.ImageUrl,
            Seller = new SellerRefResponse { Id = v.SellerId, Name = v.SellerName, Slug = v.SellerSlug },
            Available = v.IsPurchasable ? Math.Max(0, v.Available) : 0,
            IsPurchasable = v.IsPurchasable,
            IsCodAllowed = v.IsCodAllowed,
            ReturnPolicyDays = v.ReturnPolicyDays,
        }).ToList();
    }

    public async Task<IReadOnlyList<PublicSellerResponse>> GetSellersAsync(int top, CancellationToken cancellationToken = default) =>
        (await sellers.ListAsync(Math.Clamp(top, 1, 100), cancellationToken)).Select(s => ToSeller(s,
            (s.CategorySlugs ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))).ToList();

    public async Task<Result<PublicSellerResponse>> GetSellerAsync(string slug, CancellationToken cancellationToken = default)
    {
        var found = string.IsNullOrWhiteSpace(slug) ? null : await sellers.GetBySlugAsync(slug.Trim(), cancellationToken);
        if (found is null) return Error.NotFound("Catalog.SellerNotFound", "This shop is not available.");
        var (seller, cats) = found.Value;
        return ToSeller(seller, cats.Select(c => c.CategorySlug).ToArray(), includeCount: false);
    }

    private static PublicSellerResponse ToSeller(PublicSellerRecord s, string[] categorySlugs, bool includeCount = true) => new()
    {
        Id = s.Id,
        SellerCode = s.SellerCode,
        StoreName = s.StoreName,
        Slug = s.Slug,
        LogoUrl = s.LogoUrl,
        BannerUrl = s.BannerUrl,
        Description = s.Description,
        IsOfficialStore = s.IsOfficialStore,
        Rating = s.Rating,
        ApprovedAt = s.ApprovedAt,
        City = s.City,
        State = s.StateName,
        LiveProductCount = includeCount ? s.LiveProductCount : null,
        CategorySlugs = categorySlugs,
    };

    /// <summary>"3,7, 12" → [3, 7, 12]. Ignores anything that is not a positive number; at most 50 ids.</summary>
    private static IReadOnlyList<int> ParseIds(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? []
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0)
                .Where(id => id > 0)
                .Distinct()
                .Take(50)
                .ToList();
}
