using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Viento.Models.Content;

/// <summary>Home section types (content.HomeSections.Type). The storefront has one renderer per type.</summary>
public static class HomeSectionTypes
{
    public const string Hero = "hero";
    public const string CategoryStrip = "category_strip";
    public const string CategoryTiles = "category_tiles";
    public const string ProductRow = "product_row";
    public const string BannerPair = "banner_pair";
    public const string ProductTabs = "product_tabs";
    public const string FeatureBanner = "feature_banner";
    public const string ProductFeed = "product_feed";
    public const string SellerCta = "seller_cta";
    public const string Testimonials = "testimonials";
    public const string Promise = "promise";
    public const string Support = "support";
    public const string TrustBar = "trust_bar";
    public const string RichText = "rich_text";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Hero, CategoryStrip, CategoryTiles, ProductRow, BannerPair, ProductTabs, FeatureBanner, ProductFeed, SellerCta,
        Testimonials, Promise, Support, TrustBar, RichText,
    };

    /// <summary>Types that show the banners of their Placement.</summary>
    public static readonly IReadOnlySet<string> UsesBanners = new HashSet<string>(StringComparer.Ordinal) { Hero, BannerPair, FeatureBanner };
}

/// <summary>Item types (content.HomeSectionItems.ItemType).</summary>
public static class HomeSectionItemTypes
{
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        "tile", "scene", "testimonial", "perk", "spec", "chip", "contact", "trust", "link",
    };
}

/// <summary>Banner themes (content.Banners.Theme).</summary>
public static class BannerThemes
{
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { "dark", "light", "photo", "cutout" };
}

/// <summary>CMS page groups (content.CmsPages.PageGroup).</summary>
public static class PageGroups
{
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { "info", "policy", "help" };
}

// ---------------------------------------------------------------- Records (stored procedure rows)

/// <summary>content.usp_Banner_List / usp_Banner_Get row.</summary>
public sealed class BannerRecord
{
    public int Id { get; init; }
    public string Placement { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Eyebrow { get; init; }
    public string Title { get; init; } = string.Empty;
    public string? AltTitle { get; init; }
    public string? Subtitle { get; init; }
    public string? ImageUrl { get; init; }
    public string? MobileImageUrl { get; init; }
    public string? ImageAlt { get; init; }
    public string? LinkUrl { get; init; }
    public string? CtaText { get; init; }
    public string? SecondaryLinkUrl { get; init; }
    public string? SecondaryCtaText { get; init; }
    public string Theme { get; init; } = "dark";
    public string? AccentColour { get; init; }
    public string? PriceSource { get; init; }
    public int SortOrder { get; init; }
    public DateTime? StartsAt { get; init; }
    public DateTime? EndsAt { get; init; }
    public bool IsActive { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
}

/// <summary>content.usp_HomeSection_List / usp_HomeSection_Get section row.</summary>
public sealed class HomeSectionRecord
{
    public int Id { get; init; }
    public string Page { get; init; } = "home";
    public string Type { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Eyebrow { get; init; }
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
    public string? Body { get; init; }
    public string? LinkUrl { get; init; }
    public string? LinkText { get; init; }
    public string? Placement { get; init; }
    public string? SourceRule { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; }
    public DateTime? StartsAt { get; init; }
    public DateTime? EndsAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public int ItemCount { get; init; }
    public byte[] RowVer { get; init; } = [];
}

/// <summary>content.HomeSectionItems row.</summary>
public sealed class HomeSectionItemRecord
{
    public int Id { get; init; }
    public int SectionId { get; init; }
    public string ItemType { get; init; } = string.Empty;
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
    public string? Body { get; init; }
    public string? ImageUrl { get; init; }
    public string? ImageAlt { get; init; }
    public string? LinkUrl { get; init; }
    public string? CtaText { get; init; }
    public string? IconKey { get; init; }
    public string? Colour { get; init; }
    public string? Variant { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; }
}

/// <summary>Sections with their items (usp_HomeSection_List).</summary>
public sealed record HomeSectionsData(IReadOnlyList<HomeSectionRecord> Sections, IReadOnlyList<HomeSectionItemRecord> Items);

/// <summary>content.usp_Page_List / usp_Page_Get row (Body is null in lists).</summary>
public sealed class CmsPageRecord
{
    public int Id { get; init; }
    public string Slug { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? MetaDescription { get; init; }
    public string? Body { get; init; }
    public string PageGroup { get; init; } = "info";
    public int SortOrder { get; init; }
    public bool IsPublished { get; init; }
    public bool IsSystem { get; init; }
    public DateTime? PublishedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
}

/// <summary>content.usp_Setting_List / usp_Setting_Update row.</summary>
public sealed class PlatformSettingRecord
{
    public string Key { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string ValueType { get; init; } = "text";
    public string GroupName { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsPublic { get; init; }
    public int SortOrder { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public long? UpdatedBy { get; init; }
    public byte[] RowVer { get; init; } = [];
}

// ---------------------------------------------------------------- Write models

public sealed record BannerWrite(
    int? Id,
    string Placement,
    string Name,
    string? Eyebrow,
    string Title,
    string? AltTitle,
    string? Subtitle,
    string? ImageUrl,
    string? MobileImageUrl,
    string? ImageAlt,
    string? LinkUrl,
    string? CtaText,
    string? SecondaryLinkUrl,
    string? SecondaryCtaText,
    string Theme,
    string? AccentColour,
    string? PriceSource,
    int SortOrder,
    DateTime? StartsAt,
    DateTime? EndsAt,
    bool IsActive,
    byte[]? RowVer);

public sealed record HomeSectionItemWrite(
    int SortOrder,
    string ItemType,
    string? Title,
    string? Subtitle,
    string? Body,
    string? ImageUrl,
    string? ImageAlt,
    string? LinkUrl,
    string? CtaText,
    string? IconKey,
    string? Colour,
    string? Variant,
    bool IsActive);

public sealed record HomeSectionWrite(
    int? Id,
    string Page,
    string Type,
    string Name,
    string? Eyebrow,
    string? Title,
    string? Subtitle,
    string? Body,
    string? LinkUrl,
    string? LinkText,
    string? Placement,
    string? SourceRule,
    int? SortOrder,
    bool IsActive,
    DateTime? StartsAt,
    DateTime? EndsAt,
    IReadOnlyList<HomeSectionItemWrite> Items,
    byte[]? RowVer);

public sealed record CmsPageWrite(
    int? Id,
    string Slug,
    string Title,
    string? MetaDescription,
    string Body,
    string PageGroup,
    int SortOrder,
    bool IsPublished,
    byte[]? RowVer);

// ---------------------------------------------------------------- Requests

/// <summary>Create or update a banner (admin, content.manage).</summary>
public sealed class SaveBannerRequest
{
    /// <summary>Where it is shown: 'home.hero', 'home.promo', 'home.feature' or another lower-case code.</summary>
    [Required, StringLength(40, MinimumLength = 3)]
    public string Placement { get; init; } = string.Empty;

    /// <summary>Admin label (not shown to shoppers).</summary>
    [Required, StringLength(100, MinimumLength = 2)]
    public string Name { get; init; } = string.Empty;

    [StringLength(80)] public string? Eyebrow { get; init; }

    /// <summary>'|' starts a new line. {maxDiscount} = the biggest live discount.</summary>
    [Required, StringLength(150, MinimumLength = 1)]
    public string Title { get; init; } = string.Empty;

    /// <summary>Shown instead of Title when Title uses {maxDiscount} and nothing is discounted.</summary>
    [StringLength(150)] public string? AltTitle { get; init; }

    /// <summary>**bold** is allowed.</summary>
    [StringLength(400)] public string? Subtitle { get; init; }

    /// <summary>Site path (/images/...) or an uploaded picture URL (POST admin/banners/images).</summary>
    [StringLength(500)] public string? ImageUrl { get; init; }
    [StringLength(500)] public string? MobileImageUrl { get; init; }
    [StringLength(200)] public string? ImageAlt { get; init; }

    /// <summary>Site path (/collections/...) or an absolute https:// URL.</summary>
    [StringLength(500)] public string? LinkUrl { get; init; }
    [StringLength(60)] public string? CtaText { get; init; }
    [StringLength(500)] public string? SecondaryLinkUrl { get; init; }
    [StringLength(60)] public string? SecondaryCtaText { get; init; }

    /// <summary>dark, light, photo or cutout.</summary>
    [StringLength(20)] public string Theme { get; init; } = "dark";

    /// <summary>#rrggbb.</summary>
    [StringLength(7)] public string? AccentColour { get; init; }

    /// <summary>'category:&lt;slug&gt;' (cheapest product) or 'product:&lt;slug&gt;' to show a live price.</summary>
    [StringLength(160)] public string? PriceSource { get; init; }

    [Range(-100000, 100000)] public int SortOrder { get; init; }

    /// <summary>UTC. Empty = straight away.</summary>
    public DateTime? StartsAt { get; init; }

    /// <summary>UTC. Empty = no end.</summary>
    public DateTime? EndsAt { get; init; }

    public bool IsActive { get; init; } = true;

    /// <summary>From the last GET (updates only).</summary>
    public string? RowVersion { get; init; }
}

/// <summary>One entry of a home section.</summary>
public sealed class HomeSectionItemInput
{
    /// <summary>tile, scene, testimonial, perk, spec, chip, contact, trust or link.</summary>
    [Required, StringLength(20)]
    public string ItemType { get; init; } = string.Empty;

    [StringLength(150)] public string? Title { get; init; }
    [StringLength(300)] public string? Subtitle { get; init; }
    [StringLength(1000)] public string? Body { get; init; }
    [StringLength(500)] public string? ImageUrl { get; init; }
    [StringLength(200)] public string? ImageAlt { get; init; }
    [StringLength(500)] public string? LinkUrl { get; init; }
    [StringLength(60)] public string? CtaText { get; init; }

    /// <summary>Icon name such as 'truck' or 'badge-check'.</summary>
    [StringLength(40)] public string? IconKey { get; init; }

    /// <summary>#rrggbb.</summary>
    [StringLength(7)] public string? Colour { get; init; }

    /// <summary>Drawing option, e.g. 'cover' or 'contain' for tiles.</summary>
    [StringLength(20)] public string? Variant { get; init; }

    public bool IsActive { get; init; } = true;
}

/// <summary>Create or update a home section with its items (the item list is replaced).</summary>
public sealed class SaveHomeSectionRequest
{
    [Required, StringLength(30)]
    public string Type { get; init; } = string.Empty;

    /// <summary>Admin label.</summary>
    [Required, StringLength(100, MinimumLength = 2)]
    public string Name { get; init; } = string.Empty;

    [StringLength(80)] public string? Eyebrow { get; init; }
    [StringLength(200)] public string? Title { get; init; }
    [StringLength(400)] public string? Subtitle { get; init; }

    /// <summary>Markdown (rich_text sections).</summary>
    [StringLength(20000)] public string? Body { get; init; }

    [StringLength(500)] public string? LinkUrl { get; init; }
    [StringLength(60)] public string? LinkText { get; init; }

    /// <summary>Banner placement shown by hero, banner_pair and feature_banner sections.</summary>
    [StringLength(40)] public string? Placement { get; init; }

    /// <summary>Product rule as a JSON object, e.g. { "featured": true, "sort": "newest", "limit": 6 }.</summary>
    public JsonElement? SourceRule { get; init; }

    /// <summary>Empty on create = last on the page; empty on update = keep the position.</summary>
    public int? SortOrder { get; init; }

    public bool IsActive { get; init; } = true;
    public DateTime? StartsAt { get; init; }
    public DateTime? EndsAt { get; init; }

    public List<HomeSectionItemInput>? Items { get; init; }

    public string? RowVersion { get; init; }
}

/// <summary>Every section of the page, in the new order.</summary>
public sealed class ReorderHomeSectionsRequest
{
    [Required, MinLength(1)]
    public List<int> SectionIds { get; init; } = [];
}

/// <summary>Create or update a CMS page.</summary>
public sealed class SavePageRequest
{
    /// <summary>Lower-case letters, digits and hyphens, e.g. 'shipping'. The page is at /policies/{slug} or /pages/{slug}.</summary>
    [Required, StringLength(80, MinimumLength = 2)]
    public string Slug { get; init; } = string.Empty;

    [Required, StringLength(150, MinimumLength = 2)]
    public string Title { get; init; } = string.Empty;

    [StringLength(300)] public string? MetaDescription { get; init; }

    /// <summary>Markdown: ## headings, paragraphs, - lists, **bold**, *italic*, [links](/path), ![pictures](/images/x.jpg), &gt; notes.</summary>
    [Required, StringLength(100_000, MinimumLength = 1)]
    public string Body { get; init; } = string.Empty;

    /// <summary>info, policy or help.</summary>
    [StringLength(20)] public string PageGroup { get; init; } = "info";

    [Range(-100000, 100000)] public int SortOrder { get; init; }

    public bool IsPublished { get; init; }

    public string? RowVersion { get; init; }
}

/// <summary>New value of one setting.</summary>
public sealed class SettingValueInput
{
    [Required, StringLength(80)]
    public string Key { get; init; } = string.Empty;

    [StringLength(2000)]
    public string? Value { get; init; }

    public string? RowVersion { get; init; }
}

/// <summary>Several settings saved together (all or nothing).</summary>
public sealed class UpdateSettingsRequest
{
    [Required, MinLength(1)]
    public List<SettingValueInput> Settings { get; init; } = [];
}

// ---------------------------------------------------------------- Responses

public sealed class BannerResponse
{
    public int Id { get; init; }
    public string Placement { get; init; } = string.Empty;
    public string? Eyebrow { get; init; }
    public string Title { get; init; } = string.Empty;
    public string? AltTitle { get; init; }
    public string? Subtitle { get; init; }
    public string? ImageUrl { get; init; }
    public string? MobileImageUrl { get; init; }
    public string? ImageAlt { get; init; }
    public string? LinkUrl { get; init; }
    public string? CtaText { get; init; }
    public string? SecondaryLinkUrl { get; init; }
    public string? SecondaryCtaText { get; init; }
    public string Theme { get; init; } = "dark";
    public string? AccentColour { get; init; }
    public string? PriceSource { get; init; }
    public int SortOrder { get; init; }

    // Admin only (null on the storefront).
    public string? Name { get; init; }
    public bool? IsActive { get; init; }
    public DateTime? StartsAt { get; init; }
    public DateTime? EndsAt { get; init; }
    /// <summary>Admin: 'live', 'scheduled', 'expired' or 'inactive'.</summary>
    public string? State { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public string? RowVersion { get; init; }
}

public sealed class HomeSectionItemResponse
{
    public int Id { get; init; }
    public string ItemType { get; init; } = string.Empty;
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
    public string? Body { get; init; }
    public string? ImageUrl { get; init; }
    public string? ImageAlt { get; init; }
    public string? LinkUrl { get; init; }
    public string? CtaText { get; init; }
    public string? IconKey { get; init; }
    public string? Colour { get; init; }
    public string? Variant { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; }
}

public sealed class HomeSectionResponse
{
    public int Id { get; init; }
    public string Type { get; init; } = string.Empty;
    public string? Eyebrow { get; init; }
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
    public string? Body { get; init; }
    public string? LinkUrl { get; init; }
    public string? LinkText { get; init; }
    public string? Placement { get; init; }
    public JsonElement? SourceRule { get; init; }
    public int SortOrder { get; init; }
    public IReadOnlyList<HomeSectionItemResponse> Items { get; init; } = [];

    /// <summary>Storefront: the live banners of Placement (hero, banner_pair, feature_banner).</summary>
    public IReadOnlyList<BannerResponse>? Banners { get; init; }

    // Admin only.
    public string? Name { get; init; }
    public bool? IsActive { get; init; }
    public DateTime? StartsAt { get; init; }
    public DateTime? EndsAt { get; init; }
    public string? State { get; init; }
    public int? ItemCount { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public string? RowVersion { get; init; }
}

/// <summary>GET home: the sections to draw, in order.</summary>
public sealed class HomePageResponse
{
    public IReadOnlyList<HomeSectionResponse> Sections { get; init; } = [];
    public DateTime GeneratedAt { get; init; }
}

public sealed class CmsPageResponse
{
    public int Id { get; init; }
    public string Slug { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? MetaDescription { get; init; }
    /// <summary>Markdown. Null in lists.</summary>
    public string? Body { get; init; }
    public string PageGroup { get; init; } = "info";
    public int SortOrder { get; init; }
    public DateTime? UpdatedAt { get; init; }

    // Admin only.
    public bool? IsPublished { get; init; }
    public bool? IsSystem { get; init; }
    public DateTime? PublishedAt { get; init; }
    public string? RowVersion { get; init; }
}

public sealed class PlatformSettingResponse
{
    public string Key { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string ValueType { get; init; } = "text";
    public string Group { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsPublic { get; init; }
    public int SortOrder { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public string RowVersion { get; init; } = string.Empty;
}

/// <summary>An uploaded content picture.</summary>
public sealed class ContentImageResponse
{
    public string Url { get; init; } = string.Empty;
    public string Key { get; init; } = string.Empty;
}
