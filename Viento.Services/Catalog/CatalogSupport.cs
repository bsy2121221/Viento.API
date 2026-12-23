using Viento.Services.Notifications;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Viento.DataAccess.IRepositories;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.Models.Catalog;
using Viento.Models.Outbox;
using Viento.Services.Infrastructure.Messaging;
using Viento.Services.Infrastructure.Outbox;
using Viento.Services.People;

namespace Viento.Services.Catalog;

/// <summary>Bound from the "Catalog" section.</summary>
public sealed class CatalogOptions
{
    public const string SectionName = "Catalog";

    /// <summary>Largest product photo accepted (bytes). Default 5 MB.</summary>
    public long MaxImageBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>How long the category tree is cached (seconds). Admin changes clear the cache at once.</summary>
    public int CategoryCacheSeconds { get; set; } = 600;

    /// <summary>Phase 8: how long public search/product/shop/brand reads are cached (seconds). 0 = off.</summary>
    public int PublicCacheSeconds { get; set; } = 30;

    /// <summary>Phase 8: most entries kept in that cache (oldest are dropped when full).</summary>
    public int PublicCacheMaxEntries { get; set; } = 5000;
}

/// <summary>Category list cache shared by the storefront, the seller form and the admin screens.</summary>
public interface ICategoryCache
{
    Task<IReadOnlyList<CategoryRecord>> GetAsync(bool includeInactive, CancellationToken cancellationToken = default);
    void Invalidate();
}

internal sealed class CategoryCache(IMemoryCache cache, ICatalogMasterRepository repository, Microsoft.Extensions.Options.IOptions<CatalogOptions> options)
    : ICategoryCache
{
    private const string Prefix = "catalog.categories.";

    public async Task<IReadOnlyList<CategoryRecord>> GetAsync(bool includeInactive, CancellationToken cancellationToken = default)
    {
        var key = Prefix + (includeInactive ? "all" : "active");
        if (cache.TryGetValue(key, out IReadOnlyList<CategoryRecord>? cached) && cached is not null) return cached;

        var list = await repository.ListCategoriesAsync(includeInactive, cancellationToken);
        cache.Set(key, list, TimeSpan.FromSeconds(Math.Max(5, options.Value.CategoryCacheSeconds)));
        return list;
    }

    public void Invalidate()
    {
        cache.Remove(Prefix + "all");
        cache.Remove(Prefix + "active");
    }
}

/// <summary>Who is looking at a product: decides which fields are filled in.</summary>
internal enum ProductView
{
    Public,
    Seller,
    Admin,
}

internal static class CatalogMapper
{
    public static int Discount(decimal? mrp, decimal? price) =>
        mrp is > 0 && price is not null && price < mrp ? (int)Math.Floor((mrp.Value - price.Value) * 100 / mrp.Value) : 0;

    public static CategoryResponse ToCategory(CategoryRecord c, bool admin) => new()
    {
        Id = c.Id,
        ParentId = c.ParentId,
        Name = c.Name,
        Slug = c.Slug,
        Description = c.Description,
        IconKey = c.IconKey,
        ImageUrl = c.ImageUrl,
        Colour = c.Colour,
        Depth = c.Depth,
        SortOrder = c.SortOrder,
        IsActive = c.IsActive,
        IsLeaf = c.IsLeaf,
        LiveProductCount = c.LiveProductCount,
        ProductCount = admin ? c.ProductCount : null,
        CommissionPercent = admin ? c.CommissionPercent : null,
        DefaultHsnCode = admin ? c.DefaultHsnCode : null,
        DefaultGstRate = c.DefaultGstRate,
        RowVersion = admin ? RowVersion.Encode(c.RowVer) : null,
    };

    public static AttributeValueResponse ToValue(AttributeValueRecord v) => new()
    {
        Id = v.Id,
        Value = v.Value,
        Slug = v.Slug,
        ColourHex = v.ColourHex,
        SortOrder = v.SortOrder,
        IsActive = v.IsActive,
    };

    public static IReadOnlyList<CategoryAttributeResponse> ToCategoryAttributes(CategoryAttributesData data) =>
        data.Attributes.Select(a => new CategoryAttributeResponse
        {
            Id = a.Id,
            Code = a.Code,
            Name = a.Name,
            InputType = a.InputType,
            IsVariantAxis = a.IsVariantAxis,
            IsFilterable = a.IsFilterable,
            IsRequired = a.IsRequired,
            SortOrder = a.SortOrder,
            InheritedFromCategoryId = a.InheritedFromCategoryId,
            Values = data.Values.Where(v => v.AttributeId == a.Id).Select(ToValue).ToList(),
        }).ToList();

    public static IReadOnlyList<AttributeResponse> ToAttributes(AttributeListData data, bool admin) =>
        data.Attributes.Select(a => new AttributeResponse
        {
            Id = a.Id,
            Code = a.Code,
            Name = a.Name,
            InputType = a.InputType,
            IsVariantAxis = a.IsVariantAxis,
            IsFilterable = a.IsFilterable,
            SortOrder = a.SortOrder,
            IsActive = a.IsActive,
            CategoryCount = admin ? a.CategoryCount : null,
            RowVersion = admin ? RowVersion.Encode(a.RowVer) : null,
            Values = data.Values.Where(v => v.AttributeId == a.Id).Select(ToValue).ToList(),
        }).ToList();

    public static BrandResponse ToBrand(BrandRecord b, bool admin) => new()
    {
        Id = b.Id,
        Name = b.Name,
        Slug = b.Slug,
        LogoUrl = b.LogoUrl,
        IsActive = b.IsActive,
        ProductCount = admin ? b.ProductCount : null,
        RowVersion = admin ? RowVersion.Encode(b.RowVer) : null,
    };

    public static ProductCardResponse ToCard(ProductCardRecord p) => new()
    {
        Id = p.Id,
        ProductCode = p.ProductCode,
        Slug = p.Slug,
        Name = p.Name,
        ShortDescription = p.ShortDescription,
        CategoryId = p.CategoryId,
        CategoryName = p.CategoryName,
        CategorySlug = p.CategorySlug,
        BrandName = p.BrandName,
        Seller = new SellerRefResponse { Id = p.SellerId, Name = p.SellerName, Slug = p.SellerSlug, IsOfficialStore = p.IsOfficialStore },
        Price = p.Price,
        Mrp = p.Mrp,
        DiscountPercent = Discount(p.Mrp, p.Price),
        VariantCount = p.VariantCount,
        DefaultVariantId = p.DefaultVariantId,
        ImageUrl = p.PrimaryImageUrl,
        ImageNote = p.ImageNote,
        AvgRating = p.AvgRating,
        RatingCount = p.RatingCount,
        IsFeatured = p.IsFeatured,
        InStock = p.InStock,
    };

    public static ProductListItemResponse ToListItem(ProductListRecord p) => new()
    {
        Id = p.Id,
        ProductCode = p.ProductCode,
        Name = p.Name,
        Slug = p.Slug,
        Status = p.Status,
        CategoryId = p.CategoryId,
        CategoryName = p.CategoryName,
        BrandName = p.BrandName,
        Seller = new SellerRefResponse { Id = p.SellerId, Name = p.SellerName, IsOfficialStore = p.IsOfficialStore },
        Price = p.MinPrice,
        Mrp = p.MinPriceMrp,
        DiscountPercent = Discount(p.MinPriceMrp, p.MinPrice),
        VariantCount = p.VariantCount,
        ImageUrl = p.PrimaryImageUrl,
        IsFeatured = p.IsFeatured,
        ReviewNote = p.ReviewNote,
        TotalStock = p.TotalStock,
        LowStock = p.LowStock,
        SubmittedAt = p.SubmittedAt,
        ApprovedAt = p.ApprovedAt,
        CreatedAt = p.CreatedAt,
        UpdatedAt = p.UpdatedAt,
        RowVersion = RowVersion.Encode(p.RowVer),
    };

    public static StockItemResponse ToStockItem(StockListRecord s, bool includeSeller) => new()
    {
        VariantId = s.VariantId,
        ProductId = s.ProductId,
        ProductCode = s.ProductCode,
        ProductName = s.ProductName,
        ProductStatus = s.ProductStatus,
        ImageUrl = s.PrimaryImageUrl,
        Sku = s.Sku,
        VariantText = s.VariantText,
        Mrp = s.Mrp,
        SellingPrice = s.SellingPrice,
        IsActive = s.IsActive,
        Seller = includeSeller ? new SellerRefResponse { Id = s.SellerId, Name = s.SellerName } : null,
        OnHand = s.OnHand,
        Reserved = s.Reserved,
        Available = s.Available,
        LowStockThreshold = s.LowStockThreshold,
        IsLow = s.Available <= s.LowStockThreshold,
        UpdatedAt = s.UpdatedAt,
    };

    /// <summary>Path from the top-level category down to <paramref name="categoryId"/>.</summary>
    public static IReadOnlyList<FacetValueResponse> Breadcrumb(IReadOnlyList<CategoryRecord> categories, int categoryId)
    {
        var byId = categories.ToDictionary(c => c.Id);
        var path = new List<FacetValueResponse>();
        int? id = categoryId;
        while (id is { } current && byId.TryGetValue(current, out var c) && path.Count < 5)
        {
            path.Insert(0, new FacetValueResponse { Id = c.Id, Name = c.Name, Slug = c.Slug });
            id = c.ParentId;
        }
        return path;
    }

    public static ProductDetailResponse ToDetail(ProductData data, ProductView view, IReadOnlyList<CategoryRecord> categories)
    {
        var p = data.Product;
        var isPublic = view == ProductView.Public;

        var options = data.VariantValues
            .GroupBy(v => new { v.AttributeId, v.AttributeCode, v.AttributeName, v.InputType, v.AttributeSortOrder })
            .OrderBy(g => g.Key.AttributeSortOrder)
            .Select(g => new ProductOptionResponse
            {
                AttributeId = g.Key.AttributeId,
                Code = g.Key.AttributeCode,
                Name = g.Key.AttributeName,
                InputType = g.Key.InputType,
                Values = g.GroupBy(v => v.AttributeValueId)
                    .Select(x => x.First())
                    .OrderBy(v => v.ValueSortOrder)
                    .Select(v => new AttributeValueResponse { Id = v.AttributeValueId, Value = v.Value, ColourHex = v.ColourHex, SortOrder = v.ValueSortOrder })
                    .ToList(),
            })
            .ToList();

        var variants = data.Variants.Select(v => new ProductVariantResponse
        {
            Id = v.Id,
            Sku = v.Sku,
            VariantText = v.VariantText,
            Mrp = v.Mrp,
            SellingPrice = v.SellingPrice,
            DiscountPercent = Discount(v.Mrp, v.SellingPrice),
            OptionValueIds = data.VariantValues.Where(x => x.VariantId == v.Id).OrderBy(x => x.AttributeSortOrder).Select(x => x.AttributeValueId).ToList(),
            InStock = v.Available > 0,
            LowStockQuantity = isPublic && v.Available is > 0 and <= 5 ? v.Available : null,
            IsActive = isPublic ? null : v.IsActive,
            WeightGrams = isPublic ? null : v.WeightGrams,
            LengthCm = isPublic ? null : v.LengthCm,
            BreadthCm = isPublic ? null : v.BreadthCm,
            HeightCm = isPublic ? null : v.HeightCm,
            OnHand = isPublic ? null : v.OnHand,
            Reserved = isPublic ? null : v.Reserved,
            Available = isPublic ? null : v.Available,
            LowStockThreshold = isPublic ? null : v.LowStockThreshold,
        }).ToList();

        var details = data.AttributeValues
            .GroupBy(a => new { a.AttributeId, a.AttributeCode, a.AttributeName })
            .Select(g => new ProductDetailGroupResponse
            {
                AttributeId = g.Key.AttributeId,
                Code = g.Key.AttributeCode,
                Name = g.Key.AttributeName,
                Values = g.Select(a => new AttributeValueResponse { Id = a.AttributeValueId, Value = a.Value, ColourHex = a.ColourHex }).ToList(),
            })
            .ToList();

        return new ProductDetailResponse
        {
            Id = p.Id,
            ProductCode = p.ProductCode,
            Slug = p.Slug,
            Name = p.Name,
            ShortDescription = p.ShortDescription,
            Description = p.Description,
            CategoryId = p.CategoryId,
            CategoryName = p.CategoryName,
            CategorySlug = p.CategorySlug,
            Breadcrumb = Breadcrumb(categories, p.CategoryId),
            BrandId = p.BrandId,
            BrandName = p.BrandName,
            Seller = new SellerRefResponse { Id = p.SellerId, Name = p.SellerName, Slug = p.SellerSlug, IsOfficialStore = p.IsOfficialStore },
            HsnCode = p.HsnCode,
            GstRate = p.GstRate,
            ReturnPolicyDays = p.ReturnPolicyDays,
            IsCodAllowed = p.IsCodAllowed,
            IsFeatured = p.IsFeatured,
            ImageNote = p.ImageNote,
            AvgRating = p.AvgRating,
            RatingCount = p.RatingCount,
            Price = p.MinPrice,
            Mrp = p.MinPriceMrp,
            DiscountPercent = Discount(p.MinPriceMrp, p.MinPrice),
            DefaultVariantId = p.DefaultVariantId,
            Options = options,
            Variants = variants,
            Images = data.Images.Select(i => new ProductImageResponse { Id = i.Id, Url = i.Url, AltText = i.AltText, AttributeValueId = i.AttributeValueId }).ToList(),
            Specs = data.Specs.Select(s => new ProductSpecInput { Label = s.Label, Value = s.Value }).ToList(),
            Highlights = data.Highlights.Select(h => h.Text).ToList(),
            Details = details,
            Status = isPublic ? null : p.Status,
            ReviewNote = isPublic ? null : p.ReviewNote,
            SubmittedAt = isPublic ? null : p.SubmittedAt,
            ApprovedAt = isPublic ? null : p.ApprovedAt,
            UpdatedAt = isPublic ? null : p.UpdatedAt,
            RowVersion = isPublic ? null : RowVersion.Encode(p.RowVer),
            AttributeValueIds = isPublic ? null : data.AttributeValues.Select(a => a.AttributeValueId).ToList(),
            History = isPublic ? null : data.History.Select(h => new ProductHistoryResponse
            {
                FromStatus = h.FromStatus,
                ToStatus = h.ToStatus,
                Reason = h.Reason,
                At = h.At,
            }).ToList(),
        };
    }
}

/// <summary>Outbox payload for "Catalog.ProductStatusChanged" (moderation results the seller must hear about).</summary>
public sealed record ProductStatusChangedEvent(
    long ProductId,
    string ProductCode,
    string ProductName,
    ProductStatus FromStatus,
    ProductStatus ToStatus,
    string? Reason,
    string OwnerMobileE164);

internal static class CatalogEvents
{
    public const string ProductStatusChanged = "Catalog.ProductStatusChanged";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Call inside the same unit of work as the status change.</summary>
    public static Task EnqueueProductStatusChangedAsync(this IOutboxRepository outbox, ProductStatusChangedEvent e, CancellationToken cancellationToken) =>
        outbox.EnqueueAsync(ProductStatusChanged, JsonSerializer.Serialize(e, Json), cancellationToken);

    public static ProductStatusChangedEvent? Read(OutboxMessage message) =>
        JsonSerializer.Deserialize<ProductStatusChangedEvent>(message.Payload, Json);
}

/// <summary>Tells the seller when an admin approves, rejects, disables or reinstates a product (seller.product.* templates).</summary>
internal sealed class ProductStatusChangedHandler(INotificationDispatcher dispatcher, ILogger<ProductStatusChangedHandler> logger) : IOutboxMessageHandler
{
    public string MessageType => CatalogEvents.ProductStatusChanged;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var e = CatalogEvents.Read(message) ?? throw new InvalidOperationException("Empty product status payload.");
        var name = e.ProductName.Length > 40 ? e.ProductName[..40] + "..." : e.ProductName;
        var code = e.ToStatus switch
        {
            ProductStatus.Live => TemplateCodes.SellerProductApproved,
            ProductStatus.Rejected => TemplateCodes.SellerProductRejected,
            ProductStatus.Disabled => TemplateCodes.SellerProductDisabled,
            _ => null,
        };
        if (code is null)
        {
            logger.LogDebug("No notification for product {ProductCode} moving to {Status}.", e.ProductCode, e.ToStatus);
            return;
        }

        await dispatcher.DispatchAsync(new NotificationRequest(code,
            new NotificationRecipient(null, e.OwnerMobileE164, null),
            new Dictionary<string, string?>
            {
                ["productName"] = name,
                ["productCode"] = e.ProductCode,
                ["statusText"] = e.FromStatus == ProductStatus.Disabled ? "is live again" : "is approved and now live on VIENTO",
                ["reason"] = e.Reason?.Trim().TrimEnd('.'),
            }, $"/seller/products/{e.ProductId}"), message.MessageId.ToString("N"), cancellationToken);
    }
}
