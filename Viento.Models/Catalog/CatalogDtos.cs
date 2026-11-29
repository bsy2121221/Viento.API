using System.ComponentModel.DataAnnotations;
using Viento.Models.Common;

namespace Viento.Models.Catalog;

// =====================================================================================
// Requests: storefront
// =====================================================================================

/// <summary>GET products. Every filter is optional.</summary>
public sealed class ProductSearchQuery
{
    /// <summary>Words to find in the name, brand, category, colour/size, product code or SKU.</summary>
    [StringLength(100)]
    public string? Q { get; set; }

    /// <summary>Category slug; products of its sub-categories are included.</summary>
    [StringLength(120)]
    public string? Category { get; set; }

    /// <summary>Seller (shop) slug.</summary>
    [StringLength(120)]
    public string? Seller { get; set; }

    /// <summary>Brand ids, comma-separated (any of them).</summary>
    [StringLength(200)]
    public string? Brands { get; set; }

    /// <summary>Attribute value ids, comma-separated (e.g. colours and sizes). Any value within one attribute, all attributes.</summary>
    [StringLength(400)]
    public string? Values { get; set; }

    [Range(0, 10000000)]
    public decimal? MinPrice { get; set; }

    [Range(0, 10000000)]
    public decimal? MaxPrice { get; set; }

    /// <summary>Minimum discount in percent (10, 20, 30 ...).</summary>
    [Range(0, 99)]
    public byte? MinDiscount { get; set; }

    [Range(0, 5)]
    public decimal? MinRating { get; set; }

    public bool InStock { get; set; }

    public bool Featured { get; set; }

    /// <summary>relevance, newest, price_asc, price_desc, discount or rating.</summary>
    [StringLength(20)]
    public string? Sort { get; set; }

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 24;
}

// =====================================================================================
// Requests: seller products and inventory
// =====================================================================================

public sealed class ProductSpecInput
{
    [Required, StringLength(60, MinimumLength = 1)]
    public string Label { get; init; } = string.Empty;

    [Required, StringLength(300, MinimumLength = 1)]
    public string Value { get; init; } = string.Empty;
}

public sealed class ProductVariantInput
{
    /// <summary>Id of an existing variant; leave empty to add one. Variants left out of the list are removed.</summary>
    public long? Id { get; init; }

    /// <summary>Your own stock code, unique across your products.</summary>
    [Required, StringLength(40, MinimumLength = 2)]
    public string Sku { get; init; } = string.Empty;

    /// <summary>Maximum retail price (incl. GST).</summary>
    [Range(0.01, 10000000)]
    public decimal Mrp { get; init; }

    /// <summary>Your selling price (incl. GST), not above the MRP.</summary>
    [Range(0.01, 10000000)]
    public decimal SellingPrice { get; init; }

    /// <summary>Packed weight in grams (used for shipping).</summary>
    [Range(1, 100000)]
    public int WeightGrams { get; init; } = 500;

    [Range(0.1, 500)]
    public decimal? LengthCm { get; init; }

    [Range(0.1, 500)]
    public decimal? BreadthCm { get; init; }

    [Range(0.1, 500)]
    public decimal? HeightCm { get; init; }

    public bool IsActive { get; init; } = true;

    /// <summary>One value per variant option, e.g. the ids of "Red" and "M". Empty for a product without options.</summary>
    public int[] OptionValueIds { get; init; } = [];

    /// <summary>Units in stock. Leave empty to keep the current stock (new variants start at 0).</summary>
    [Range(0, 1000000)]
    public int? Stock { get; init; }

    /// <summary>Alert when available stock falls to this level.</summary>
    [Range(0, 100000)]
    public int? LowStockThreshold { get; init; }
}

public sealed class SaveProductRequest
{
    /// <summary>The most specific (leaf) category.</summary>
    [Range(1, int.MaxValue, ErrorMessage = "Choose a category.")]
    public int CategoryId { get; init; }

    public int? BrandId { get; init; }

    [Required, StringLength(200, MinimumLength = 3)]
    public string Name { get; init; } = string.Empty;

    /// <summary>Product link. Generated from the name when empty; fixed once the product is approved.</summary>
    [StringLength(160)]
    public string? Slug { get; init; }

    [StringLength(300)]
    public string? ShortDescription { get; init; }

    [StringLength(4000)]
    public string? Description { get; init; }

    /// <summary>4, 6 or 8 digit HSN code.</summary>
    [StringLength(8)]
    public string? HsnCode { get; init; }

    /// <summary>0, 0.25, 1.5, 3, 5, 12, 18, 28 or 40.</summary>
    [Range(0, 40)]
    public decimal GstRate { get; init; } = 18;

    [Range(0, 30)]
    public byte ReturnPolicyDays { get; init; } = 7;

    public bool IsCodAllowed { get; init; } = true;

    [StringLength(200)]
    public string? ImageNote { get; init; }

    [MaxLength(40)]
    public ProductSpecInput[] Specs { get; init; } = [];

    /// <summary>Up to 10 short bullet points.</summary>
    [MaxLength(10)]
    public string[] Highlights { get; init; } = [];

    /// <summary>Product details that are not variant options (e.g. Material = Cotton).</summary>
    [MaxLength(50)]
    public int[] AttributeValueIds { get; init; } = [];

    [Required, MinLength(1, ErrorMessage = "Add at least one variant."), MaxLength(100)]
    public ProductVariantInput[] Variants { get; init; } = [];

    /// <summary>rowVersion from the last GET, so two windows cannot overwrite each other.</summary>
    public string? RowVersion { get; init; }
}

public sealed class SellerProductListQuery : PagedRequest
{
    public ProductStatus? Status { get; set; }

    public int? CategoryId { get; set; }

    /// <summary>Name, product code or SKU.</summary>
    [StringLength(100)]
    public string? Search { get; set; }

    /// <summary>Only products with a variant at or below its low-stock alert.</summary>
    public bool LowStock { get; set; }

    public SellerProductListQuery() => SortDir = "desc";
}

public sealed class AdminProductListQuery : PagedRequest
{
    public ProductStatus? Status { get; set; }

    public long? SellerId { get; set; }

    public int? CategoryId { get; set; }

    [StringLength(100)]
    public string? Search { get; set; }

    public AdminProductListQuery() => SortDir = "desc";
}

public sealed class ReorderImagesRequest
{
    /// <summary>Every photo id of the product, in the new order. The first one becomes the main photo.</summary>
    [Required, MinLength(1)]
    public long[] ImageIds { get; init; } = [];
}

public sealed class ProductStatusRequest
{
    /// <summary>Required to reject or disable. The seller sees it.</summary>
    [StringLength(1000)]
    public string? Reason { get; init; }

    public string? RowVersion { get; init; }
}

public sealed class SetFeaturedRequest
{
    public bool IsFeatured { get; init; }
}

public sealed class StockListQuery : PagedRequest
{
    [StringLength(100)]
    public string? Search { get; set; }

    /// <summary>"low" (at or below the alert level) or "out" (none available).</summary>
    [StringLength(10)]
    public string? Filter { get; set; }

    public long? SellerId { get; set; }

    public StockListQuery()
    {
        PageSize = 50;
    }
}

public sealed class InventoryUpdateItem
{
    [Range(1, long.MaxValue)]
    public long VariantId { get; init; }

    /// <summary>New on-hand quantity (absolute, not a difference).</summary>
    [Range(0, 1000000)]
    public int? OnHand { get; init; }

    [Range(0, 100000)]
    public int? LowStockThreshold { get; init; }

    /// <summary>Send both MRP and selling price to change the price. Price changes do not need approval.</summary>
    [Range(0.01, 10000000)]
    public decimal? Mrp { get; init; }

    [Range(0.01, 10000000)]
    public decimal? SellingPrice { get; init; }
}

public sealed class InventoryUpdateRequest
{
    [Required, MinLength(1), MaxLength(500)]
    public InventoryUpdateItem[] Items { get; init; } = [];

    /// <summary>restock or adjustment (default).</summary>
    public StockChangeReason Reason { get; init; } = StockChangeReason.Adjustment;

    [StringLength(200)]
    public string? Note { get; init; }
}

// =====================================================================================
// Requests: admin catalogue
// =====================================================================================

public sealed class SaveCategoryRequest
{
    public int? ParentId { get; init; }

    [Required, StringLength(100, MinimumLength = 2)]
    public string Name { get; init; } = string.Empty;

    /// <summary>Generated from the name when empty.</summary>
    [StringLength(120)]
    public string? Slug { get; init; }

    [StringLength(500)]
    public string? Description { get; init; }

    [StringLength(30)]
    public string? IconKey { get; init; }

    [StringLength(500)]
    public string? ImageUrl { get; init; }

    /// <summary>#RRGGBB</summary>
    [RegularExpression("^#[0-9a-fA-F]{6}$", ErrorMessage = "Enter the colour as #RRGGBB.")]
    public string? Colour { get; init; }

    public int SortOrder { get; init; }

    public bool IsActive { get; init; } = true;

    [Range(0, 50)]
    public decimal? CommissionPercent { get; init; }

    [RegularExpression(@"^(\d{4}|\d{6}|\d{8})$", ErrorMessage = "The HSN code must be 4, 6 or 8 digits.")]
    public string? DefaultHsnCode { get; init; }

    [Range(0, 40)]
    public decimal? DefaultGstRate { get; init; }

    public string? RowVersion { get; init; }
}

public sealed class CategoryAttributeInput
{
    [Range(1, int.MaxValue)]
    public int AttributeId { get; init; }

    public bool IsRequired { get; init; }
}

public sealed class SetCategoryAttributesRequest
{
    /// <summary>Attributes mapped directly to the category, in display order. Sub-categories inherit them.</summary>
    [MaxLength(30)]
    public CategoryAttributeInput[] Attributes { get; init; } = [];
}

public sealed class SaveBrandRequest
{
    [Required, StringLength(100, MinimumLength = 2)]
    public string Name { get; init; } = string.Empty;

    [StringLength(120)]
    public string? Slug { get; init; }

    [StringLength(500)]
    public string? LogoUrl { get; init; }

    public bool IsActive { get; init; } = true;

    public string? RowVersion { get; init; }
}

public sealed class SaveAttributeRequest
{
    /// <summary>Stable code, e.g. "colour". Generated from the name when empty.</summary>
    [StringLength(40)]
    public string? Code { get; init; }

    [Required, StringLength(60, MinimumLength = 2)]
    public string Name { get; init; } = string.Empty;

    public AttributeInputType InputType { get; init; } = AttributeInputType.Text;

    /// <summary>True when the values tell variants apart (colour, size).</summary>
    public bool IsVariantAxis { get; init; }

    public bool IsFilterable { get; init; } = true;

    public int SortOrder { get; init; }

    public bool IsActive { get; init; } = true;

    public string? RowVersion { get; init; }
}

public sealed class SaveAttributeValueRequest
{
    [Required, StringLength(60, MinimumLength = 1)]
    public string Value { get; init; } = string.Empty;

    [StringLength(60)]
    public string? Slug { get; init; }

    /// <summary>#RRGGBB, required for colour attributes.</summary>
    [RegularExpression("^#[0-9a-fA-F]{6}$", ErrorMessage = "Enter the colour as #RRGGBB.")]
    public string? ColourHex { get; init; }

    public int SortOrder { get; init; }

    public bool IsActive { get; init; } = true;
}

// =====================================================================================
// Responses
// =====================================================================================

public sealed class CategoryResponse
{
    public int Id { get; init; }
    public int? ParentId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string? IconKey { get; init; }
    public string? ImageUrl { get; init; }
    public string? Colour { get; init; }
    public int Depth { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; }

    /// <summary>Products can only be listed in leaf categories.</summary>
    public bool IsLeaf { get; init; }

    /// <summary>Live products in this category and its sub-categories.</summary>
    public int LiveProductCount { get; init; }

    // Admin only (null on the storefront).
    public int? ProductCount { get; init; }
    public decimal? CommissionPercent { get; init; }
    public string? DefaultHsnCode { get; init; }
    public decimal? DefaultGstRate { get; init; }
    public string? RowVersion { get; init; }
}

public sealed class AttributeValueResponse
{
    public int Id { get; init; }
    public string Value { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string? ColourHex { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; } = true;
}

public sealed class AttributeResponse
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public AttributeInputType InputType { get; init; }
    public bool IsVariantAxis { get; init; }
    public bool IsFilterable { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; } = true;
    public int? CategoryCount { get; init; }
    public string? RowVersion { get; init; }
    public IReadOnlyList<AttributeValueResponse> Values { get; init; } = [];
}

/// <summary>An attribute as it applies to one category (for the product form and category admin).</summary>
public sealed class CategoryAttributeResponse
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public AttributeInputType InputType { get; init; }
    public bool IsVariantAxis { get; init; }
    public bool IsFilterable { get; init; }
    public bool IsRequired { get; init; }
    public int SortOrder { get; init; }

    /// <summary>Set when the mapping comes from a parent category.</summary>
    public int? InheritedFromCategoryId { get; init; }

    public IReadOnlyList<AttributeValueResponse> Values { get; init; } = [];
}

public sealed class BrandResponse
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string? LogoUrl { get; init; }
    public bool IsActive { get; init; }
    public int? ProductCount { get; init; }
    public string? RowVersion { get; init; }
}

public sealed class SellerRefResponse
{
    public long Id { get; init; }
    public string? Name { get; init; }
    public string? Slug { get; init; }
    public bool IsOfficialStore { get; init; }
}

/// <summary>Product tile on listings and search results.</summary>
public sealed class ProductCardResponse
{
    public long Id { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? ShortDescription { get; init; }
    public int CategoryId { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public string CategorySlug { get; init; } = string.Empty;
    public string? BrandName { get; init; }
    public SellerRefResponse Seller { get; init; } = new();

    /// <summary>Cheapest variant's selling price.</summary>
    public decimal Price { get; init; }

    /// <summary>MRP of the cheapest variant.</summary>
    public decimal Mrp { get; init; }

    public int DiscountPercent { get; init; }
    public int VariantCount { get; init; }

    /// <summary>Add this variant to the cart directly when <see cref="VariantCount"/> is 1.</summary>
    public long? DefaultVariantId { get; init; }

    public string? ImageUrl { get; init; }
    public string? ImageNote { get; init; }
    public decimal AvgRating { get; init; }
    public int RatingCount { get; init; }
    public bool IsFeatured { get; init; }
    public bool InStock { get; init; }
}

public sealed class FacetValueResponse
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Slug { get; init; }
    public string? ColourHex { get; init; }
    public int Count { get; init; }
}

public sealed class AttributeFacetResponse
{
    public int AttributeId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public AttributeInputType InputType { get; init; }
    public IReadOnlyList<FacetValueResponse> Values { get; init; } = [];
}

public sealed class SearchFacetsResponse
{
    /// <summary>Sub-categories of the selected category (top level when none is selected).</summary>
    public IReadOnlyList<FacetValueResponse> Categories { get; init; } = [];
    public IReadOnlyList<FacetValueResponse> Brands { get; init; } = [];
    public IReadOnlyList<AttributeFacetResponse> Attributes { get; init; } = [];
    public decimal? MinPrice { get; init; }
    public decimal? MaxPrice { get; init; }
}

public sealed class ProductSearchResponse
{
    public IReadOnlyList<ProductCardResponse> Items { get; init; } = [];
    public int PageNumber { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
    public bool HasNextPage { get; init; }

    /// <summary>The category the search was limited to, if any.</summary>
    public CategoryResponse? Category { get; init; }

    public SearchFacetsResponse Facets { get; init; } = new();
}

public sealed class ProductOptionResponse
{
    public int AttributeId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public AttributeInputType InputType { get; init; }
    public IReadOnlyList<AttributeValueResponse> Values { get; init; } = [];
}

public sealed class ProductVariantResponse
{
    public long Id { get; init; }
    public string Sku { get; init; } = string.Empty;
    public string? VariantText { get; init; }
    public decimal Mrp { get; init; }
    public decimal SellingPrice { get; init; }
    public int DiscountPercent { get; init; }
    public IReadOnlyList<int> OptionValueIds { get; init; } = [];
    public bool InStock { get; init; }

    /// <summary>Storefront: shown as "Only N left" when 5 or fewer are available; null otherwise.</summary>
    public int? LowStockQuantity { get; init; }

    // Seller panel and admin only.
    public bool? IsActive { get; init; }
    public int? WeightGrams { get; init; }
    public decimal? LengthCm { get; init; }
    public decimal? BreadthCm { get; init; }
    public decimal? HeightCm { get; init; }
    public int? OnHand { get; init; }
    public int? Reserved { get; init; }
    public int? Available { get; init; }
    public int? LowStockThreshold { get; init; }
}

public sealed class ProductImageResponse
{
    public long Id { get; init; }
    public string Url { get; init; } = string.Empty;
    public string? AltText { get; init; }

    /// <summary>The colour (attribute value) this photo shows, if set.</summary>
    public int? AttributeValueId { get; init; }
}

public sealed class ProductDetailGroupResponse
{
    public int AttributeId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public IReadOnlyList<AttributeValueResponse> Values { get; init; } = [];
}

public sealed class ProductHistoryResponse
{
    public ProductStatus? FromStatus { get; init; }
    public ProductStatus ToStatus { get; init; }
    public string? Reason { get; init; }
    public DateTime At { get; init; }
}

/// <summary>Full product: product page (storefront), product form (seller) and moderation (admin).</summary>
public sealed class ProductDetailResponse
{
    public long Id { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? ShortDescription { get; init; }
    public string? Description { get; init; }
    public int CategoryId { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public string CategorySlug { get; init; } = string.Empty;

    /// <summary>Category path from the top level down to the product's category.</summary>
    public IReadOnlyList<FacetValueResponse> Breadcrumb { get; init; } = [];

    public int? BrandId { get; init; }
    public string? BrandName { get; init; }
    public SellerRefResponse Seller { get; init; } = new();
    public string? HsnCode { get; init; }
    public decimal GstRate { get; init; }
    public int ReturnPolicyDays { get; init; }
    public bool IsCodAllowed { get; init; }
    public bool IsFeatured { get; init; }
    public string? ImageNote { get; init; }
    public decimal AvgRating { get; init; }
    public int RatingCount { get; init; }
    public decimal? Price { get; init; }
    public decimal? Mrp { get; init; }
    public int DiscountPercent { get; init; }
    public long? DefaultVariantId { get; init; }

    /// <summary>Variant options (Colour, Size) with the values this product's variants use.</summary>
    public IReadOnlyList<ProductOptionResponse> Options { get; init; } = [];

    public IReadOnlyList<ProductVariantResponse> Variants { get; init; } = [];
    public IReadOnlyList<ProductImageResponse> Images { get; init; } = [];
    public IReadOnlyList<ProductSpecInput> Specs { get; init; } = [];
    public IReadOnlyList<string> Highlights { get; init; } = [];

    /// <summary>Non-variant details (Material, Occasion).</summary>
    public IReadOnlyList<ProductDetailGroupResponse> Details { get; init; } = [];

    // Seller panel and admin only.
    public ProductStatus? Status { get; init; }
    public string? ReviewNote { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public string? RowVersion { get; init; }
    public IReadOnlyList<int>? AttributeValueIds { get; init; }
    public IReadOnlyList<ProductHistoryResponse>? History { get; init; }
}

public sealed class ProductListItemResponse
{
    public long Id { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public ProductStatus Status { get; init; }
    public int CategoryId { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public string? BrandName { get; init; }
    public SellerRefResponse Seller { get; init; } = new();
    public decimal? Price { get; init; }
    public decimal? Mrp { get; init; }
    public int DiscountPercent { get; init; }
    public int VariantCount { get; init; }
    public string? ImageUrl { get; init; }
    public bool IsFeatured { get; init; }
    public string? ReviewNote { get; init; }
    public int TotalStock { get; init; }
    public bool LowStock { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public string RowVersion { get; init; } = string.Empty;
}

/// <summary>Current price and availability of a variant (cart lines).</summary>
public sealed class VariantLookupResponse
{
    public long VariantId { get; init; }
    public long ProductId { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string ProductName { get; init; } = string.Empty;
    public string ProductSlug { get; init; } = string.Empty;
    public string Sku { get; init; } = string.Empty;
    public string? VariantText { get; init; }
    public decimal Mrp { get; init; }
    public decimal SellingPrice { get; init; }
    public string? ImageUrl { get; init; }
    public SellerRefResponse Seller { get; init; } = new();
    public int Available { get; init; }

    /// <summary>False when the product is no longer live or the variant was removed.</summary>
    public bool IsPurchasable { get; init; }

    public bool IsCodAllowed { get; init; }
    public int ReturnPolicyDays { get; init; }
}

public sealed class StockItemResponse
{
    public long VariantId { get; init; }
    public long ProductId { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string ProductName { get; init; } = string.Empty;
    public ProductStatus ProductStatus { get; init; }
    public string? ImageUrl { get; init; }
    public string Sku { get; init; } = string.Empty;
    public string? VariantText { get; init; }
    public decimal Mrp { get; init; }
    public decimal SellingPrice { get; init; }
    public bool IsActive { get; init; }
    public SellerRefResponse? Seller { get; init; }
    public int OnHand { get; init; }
    public int Reserved { get; init; }
    public int Available { get; init; }
    public int LowStockThreshold { get; init; }
    public bool IsLow { get; init; }
    public DateTime UpdatedAt { get; init; }
}

public sealed class StockSummaryResponse
{
    public int VariantCount { get; init; }
    public int LowStockCount { get; init; }
    public int OutOfStockCount { get; init; }
    public long UnitsAvailable { get; init; }
}

public sealed class PublicSellerResponse
{
    public long Id { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string StoreName { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string? LogoUrl { get; init; }
    public string? BannerUrl { get; init; }
    public string? Description { get; init; }
    public bool IsOfficialStore { get; init; }
    public decimal? Rating { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public string? City { get; init; }
    public string? State { get; init; }
    public int? LiveProductCount { get; init; }
    public IReadOnlyList<string> CategorySlugs { get; init; } = [];
}
