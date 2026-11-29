namespace Viento.Models.Catalog;

/// <summary>Values match catalog.Products.Status.</summary>
public enum ProductStatus : byte
{
    Draft = 1,
    Pending = 2,
    Live = 3,
    Rejected = 4,
    Disabled = 5,
    Paused = 6,
}

/// <summary>Values match catalog.Attributes.InputType.</summary>
public enum AttributeInputType : byte
{
    Text = 1,
    Colour = 2,
}

/// <summary>Values match inventory.StockMovements.Reason.</summary>
public enum StockChangeReason : byte
{
    Initial = 1,
    Restock = 2,
    Adjustment = 3,
    Order = 4,
    Cancellation = 5,
    Return = 6,
}

/// <summary>Moderation and visibility actions on a product.</summary>
public enum ProductAction
{
    Approve,
    Reject,
    Disable,
    Reinstate,
    Pause,
    Resume,
    Withdraw,
}

// ---- Rows returned by the catalog / inventory procedures (internal; mapped to DTOs before leaving the API) ----

/// <summary>catalog.usp_Category_List.</summary>
public sealed class CategoryRecord
{
    public int Id { get; init; }
    public int? ParentId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string? IconKey { get; init; }
    public string? ImageUrl { get; init; }
    public string? Colour { get; init; }
    public byte Depth { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; }
    public decimal? CommissionPercent { get; init; }
    public string? DefaultHsnCode { get; init; }
    public decimal? DefaultGstRate { get; init; }
    public bool IsLeaf { get; init; }
    public int LiveProductCount { get; init; }
    public int ProductCount { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
}

/// <summary>catalog.usp_Category_GetAttributes, result set 1.</summary>
public sealed class CategoryAttributeRecord
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public AttributeInputType InputType { get; init; }
    public bool IsVariantAxis { get; init; }
    public bool IsFilterable { get; init; }
    public bool IsRequired { get; init; }
    public int SortOrder { get; init; }
    public int? InheritedFromCategoryId { get; init; }
}

/// <summary>catalog.usp_Brand_List.</summary>
public sealed class BrandRecord
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string? LogoUrl { get; init; }
    public bool IsActive { get; init; }
    public int ProductCount { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
}

/// <summary>catalog.usp_Attribute_List, result set 1.</summary>
public sealed class AttributeRecord
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public AttributeInputType InputType { get; init; }
    public bool IsVariantAxis { get; init; }
    public bool IsFilterable { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; }
    public int CategoryCount { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
}

/// <summary>Attribute values (catalog.usp_Attribute_List and usp_Category_GetAttributes, result set 2).</summary>
public sealed class AttributeValueRecord
{
    public int Id { get; init; }
    public int AttributeId { get; init; }
    public string Value { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string? ColourHex { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; } = true;
}

public sealed record CategoryAttributesData(IReadOnlyList<CategoryAttributeRecord> Attributes, IReadOnlyList<AttributeValueRecord> Values);

public sealed record AttributeListData(IReadOnlyList<AttributeRecord> Attributes, IReadOnlyList<AttributeValueRecord> Values);

/// <summary>catalog.usp_Product_Get, result set 1.</summary>
public sealed class ProductRecord
{
    public long Id { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public long SellerId { get; init; }
    public int CategoryId { get; init; }
    public int? BrandId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string? ShortDescription { get; init; }
    public string? Description { get; init; }
    public string? HsnCode { get; init; }
    public decimal GstRate { get; init; }
    public ProductStatus Status { get; init; }
    public byte ReturnPolicyDays { get; init; }
    public bool IsCodAllowed { get; init; }
    public bool IsFeatured { get; init; }
    public string? ImageNote { get; init; }
    public decimal AvgRating { get; init; }
    public int RatingCount { get; init; }
    public decimal? MinPrice { get; init; }
    public decimal? MinPriceMrp { get; init; }
    public byte MaxDiscountPercent { get; init; }
    public int VariantCount { get; init; }
    public long? DefaultVariantId { get; init; }
    public string? PrimaryImageUrl { get; init; }
    public string? ReviewNote { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
    public string CategoryName { get; init; } = string.Empty;
    public string CategorySlug { get; init; } = string.Empty;
    public string? BrandName { get; init; }
    public string? BrandSlug { get; init; }
    public string? SellerName { get; init; }
    public string? SellerSlug { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public bool IsOfficialStore { get; init; }
    public byte SellerStatus { get; init; }
}

/// <summary>catalog.usp_Product_Get, result set 2.</summary>
public sealed class VariantRecord
{
    public long Id { get; init; }
    public string Sku { get; init; } = string.Empty;
    public string? VariantText { get; init; }
    public decimal Mrp { get; init; }
    public decimal SellingPrice { get; init; }
    public int WeightGrams { get; init; }
    public decimal? LengthCm { get; init; }
    public decimal? BreadthCm { get; init; }
    public decimal? HeightCm { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; }
    public byte[] RowVer { get; init; } = [];
    public int OnHand { get; init; }
    public int Reserved { get; init; }
    public int Available { get; init; }
    public int LowStockThreshold { get; init; }
}

/// <summary>catalog.usp_Product_Get, result set 3.</summary>
public sealed class VariantValueRecord
{
    public long VariantId { get; init; }
    public int AttributeId { get; init; }
    public string AttributeCode { get; init; } = string.Empty;
    public string AttributeName { get; init; } = string.Empty;
    public AttributeInputType InputType { get; init; }
    public int AttributeValueId { get; init; }
    public string Value { get; init; } = string.Empty;
    public string? ColourHex { get; init; }
    public int AttributeSortOrder { get; init; }
    public int ValueSortOrder { get; init; }
}

/// <summary>catalog.usp_Product_Get, result set 4 (and usp_ProductImage_Add).</summary>
public sealed class ProductImageRecord
{
    public long Id { get; init; }
    public int? AttributeValueId { get; init; }
    public string Url { get; init; } = string.Empty;
    public string? AltText { get; init; }
    public int SortOrder { get; init; }
}

public sealed class ProductSpecRecord
{
    public string Label { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
}

public sealed class ProductHighlightRecord
{
    public string Text { get; init; } = string.Empty;
}

/// <summary>catalog.usp_Product_Get, result set 7.</summary>
public sealed class ProductAttributeValueRecord
{
    public int AttributeId { get; init; }
    public string AttributeCode { get; init; } = string.Empty;
    public string AttributeName { get; init; } = string.Empty;
    public int AttributeValueId { get; init; }
    public string Value { get; init; } = string.Empty;
    public string? ColourHex { get; init; }
}

public sealed class ProductHistoryRecord
{
    public ProductStatus? FromStatus { get; init; }
    public ProductStatus ToStatus { get; init; }
    public string? Reason { get; init; }
    public long? ByUserId { get; init; }
    public DateTime At { get; init; }
}

public sealed record ProductData(
    ProductRecord Product,
    IReadOnlyList<VariantRecord> Variants,
    IReadOnlyList<VariantValueRecord> VariantValues,
    IReadOnlyList<ProductImageRecord> Images,
    IReadOnlyList<ProductSpecRecord> Specs,
    IReadOnlyList<ProductHighlightRecord> Highlights,
    IReadOnlyList<ProductAttributeValueRecord> AttributeValues,
    IReadOnlyList<ProductHistoryRecord> History);

/// <summary>catalog.usp_Product_List.</summary>
public sealed class ProductListRecord
{
    public long Id { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public ProductStatus Status { get; init; }
    public long SellerId { get; init; }
    public int CategoryId { get; init; }
    public int? BrandId { get; init; }
    public decimal? MinPrice { get; init; }
    public decimal? MinPriceMrp { get; init; }
    public byte MaxDiscountPercent { get; init; }
    public int VariantCount { get; init; }
    public string? PrimaryImageUrl { get; init; }
    public bool IsFeatured { get; init; }
    public string? ReviewNote { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
    public string CategoryName { get; init; } = string.Empty;
    public string? BrandName { get; init; }
    public string? SellerName { get; init; }
    public bool IsOfficialStore { get; init; }
    public int TotalStock { get; init; }
    public bool LowStock { get; init; }
}

public sealed class ProductStatusCount
{
    public ProductStatus Status { get; init; }
    public int Count { get; init; }
}

/// <summary>catalog.usp_Product_Search, result set 1.</summary>
public sealed class ProductCardRecord
{
    public long Id { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? ShortDescription { get; init; }
    public int CategoryId { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public string CategorySlug { get; init; } = string.Empty;
    public int? BrandId { get; init; }
    public string? BrandName { get; init; }
    public long SellerId { get; init; }
    public string? SellerName { get; init; }
    public string? SellerSlug { get; init; }
    public bool IsOfficialStore { get; init; }
    public decimal Price { get; init; }
    public decimal Mrp { get; init; }
    public byte MaxDiscountPercent { get; init; }
    public int VariantCount { get; init; }
    public long? DefaultVariantId { get; init; }
    public string? PrimaryImageUrl { get; init; }
    public string? ImageNote { get; init; }
    public decimal AvgRating { get; init; }
    public int RatingCount { get; init; }
    public bool IsFeatured { get; init; }
    public bool InStock { get; init; }
    public DateTime? ApprovedAt { get; init; }
}

public sealed class CategoryFacetRecord
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public int Count { get; init; }
}

public sealed class BrandFacetRecord
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public int Count { get; init; }
}

public sealed class AttributeFacetRecord
{
    public int AttributeId { get; init; }
    public string AttributeCode { get; init; } = string.Empty;
    public string AttributeName { get; init; } = string.Empty;
    public AttributeInputType InputType { get; init; }
    public int AttributeValueId { get; init; }
    public string Value { get; init; } = string.Empty;
    public string? ColourHex { get; init; }
    public int Count { get; init; }
}

public sealed class PriceRangeRecord
{
    public decimal? MinPrice { get; init; }
    public decimal? MaxPrice { get; init; }
}

public sealed record ProductSearchData(
    IReadOnlyList<ProductCardRecord> Items,
    int TotalCount,
    IReadOnlyList<CategoryFacetRecord> Categories,
    IReadOnlyList<BrandFacetRecord> Brands,
    IReadOnlyList<AttributeFacetRecord> Attributes,
    PriceRangeRecord? PriceRange);

/// <summary>Search filters after validation (ids parsed, sort white-listed).</summary>
public sealed record ProductSearchCriteria(
    string? Search,
    int? CategoryId,
    long? SellerId,
    IReadOnlyList<int> BrandIds,
    IReadOnlyList<int> AttributeValueIds,
    decimal? MinPrice,
    decimal? MaxPrice,
    byte? MinDiscount,
    decimal? MinRating,
    bool InStockOnly,
    bool FeaturedOnly,
    int PageNumber,
    int PageSize,
    string? SortBy);

/// <summary>catalog.usp_Variant_GetMany.</summary>
public sealed class VariantLookupRecord
{
    public long VariantId { get; init; }
    public long ProductId { get; init; }
    public string Sku { get; init; } = string.Empty;
    public string? VariantText { get; init; }
    public decimal Mrp { get; init; }
    public decimal SellingPrice { get; init; }
    public int WeightGrams { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string ProductName { get; init; } = string.Empty;
    public string ProductSlug { get; init; } = string.Empty;
    public int CategoryId { get; init; }
    public bool IsCodAllowed { get; init; }
    public byte ReturnPolicyDays { get; init; }
    public decimal GstRate { get; init; }
    public string? HsnCode { get; init; }
    public string? ImageUrl { get; init; }
    public long SellerId { get; init; }
    public string? SellerName { get; init; }
    public string? SellerSlug { get; init; }
    public int Available { get; init; }
    public bool IsPurchasable { get; init; }
}

/// <summary>inventory.usp_Stock_List.</summary>
public sealed class StockListRecord
{
    public long VariantId { get; init; }
    public long ProductId { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string ProductName { get; init; } = string.Empty;
    public ProductStatus ProductStatus { get; init; }
    public string? PrimaryImageUrl { get; init; }
    public string Sku { get; init; } = string.Empty;
    public string? VariantText { get; init; }
    public decimal Mrp { get; init; }
    public decimal SellingPrice { get; init; }
    public bool IsActive { get; init; }
    public long SellerId { get; init; }
    public string? SellerName { get; init; }
    public int OnHand { get; init; }
    public int Reserved { get; init; }
    public int Available { get; init; }
    public int LowStockThreshold { get; init; }
    public DateTime UpdatedAt { get; init; }
}

/// <summary>inventory.usp_Stock_Summary.</summary>
public sealed class StockSummaryRecord
{
    public int VariantCount { get; init; }
    public int LowStockCount { get; init; }
    public int OutOfStockCount { get; init; }
    public long UnitsAvailable { get; init; }
}

/// <summary>sellers.usp_Seller_GetPublic and usp_Seller_ListPublic.</summary>
public sealed class PublicSellerRecord
{
    public long Id { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string StoreName { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string? LogoUrl { get; init; }
    public string? BannerUrl { get; init; }
    public string? Description { get; init; }
    public string? SupportEmail { get; init; }
    public bool IsOfficialStore { get; init; }
    public decimal? Rating { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public string? City { get; init; }
    public string? StateName { get; init; }
    public int LiveProductCount { get; init; }
    public string? CategorySlugs { get; init; }
}

public sealed class SellerCategoryRecord
{
    public string CategorySlug { get; init; } = string.Empty;
    public int? CategoryId { get; init; }
}

// ---- Writes ----

public sealed record CategoryWrite(
    int? Id, int? ParentId, string Name, string Slug, string? Description, string? IconKey, string? ImageUrl, string? Colour,
    int SortOrder, bool IsActive, decimal? CommissionPercent, string? DefaultHsnCode, decimal? DefaultGstRate, byte[]? RowVer);

public sealed record BrandWrite(int? Id, string Name, string Slug, string? LogoUrl, bool IsActive, byte[]? RowVer);

public sealed record AttributeWrite(
    int? Id, string Code, string Name, AttributeInputType InputType, bool IsVariantAxis, bool IsFilterable, int SortOrder, bool IsActive, byte[]? RowVer);

public sealed record AttributeValueWrite(int? Id, int AttributeId, string Value, string Slug, string? ColourHex, int SortOrder, bool IsActive);

public sealed record VariantWrite(
    int RowKey, long? Id, string Sku, decimal Mrp, decimal SellingPrice, int WeightGrams, decimal? LengthCm, decimal? BreadthCm,
    decimal? HeightCm, bool IsActive, IReadOnlyList<int> OptionValueIds);

public sealed record ProductWrite(
    long? ProductId,
    byte[]? RowVer,
    int CategoryId,
    int? BrandId,
    string Name,
    string Slug,
    string? ShortDescription,
    string? Description,
    string? HsnCode,
    decimal GstRate,
    byte ReturnPolicyDays,
    bool IsCodAllowed,
    string? ImageNote,
    IReadOnlyList<VariantWrite> Variants,
    IReadOnlyList<(string Label, string Value)> Specs,
    IReadOnlyList<string> Highlights,
    IReadOnlyList<int> AttributeValueIds,
    bool AutoApprove);

public sealed class ProductSaveResult
{
    public long Id { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public ProductStatus Status { get; init; }
}

public sealed class VariantKeyRecord
{
    public int RowKey { get; init; }
    public long VariantId { get; init; }
}

public sealed record ProductSaveData(ProductSaveResult Product, IReadOnlyList<VariantKeyRecord> Variants);

public sealed class ProductStatusChangeRecord
{
    public long Id { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public long SellerId { get; init; }
    public ProductStatus FromStatus { get; init; }
    public ProductStatus ToStatus { get; init; }
    public string? ReviewNote { get; init; }
}

public sealed record ProductImageWrite(string? FileKey, string Url, string? AltText, int? AttributeValueId, long? SizeBytes);

public sealed record StockLevelWrite(long VariantId, int OnHand, int? LowStockThreshold);

public sealed record VariantPriceWrite(long VariantId, decimal Mrp, decimal SellingPrice);
