using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Viento.Models.Common;
using Viento.Models.Content;
using Viento.Services.People;

namespace Viento.Services.Content;

/// <summary>Bound from the "Content" section.</summary>
public sealed class ContentOptions
{
    public const string SectionName = "Content";

    /// <summary>How long the storefront's home page, banners, pages and settings are cached. Any admin save clears the cache.</summary>
    public int CacheSeconds { get; set; } = 60;

    /// <summary>Largest banner / home picture upload.</summary>
    public long MaxImageBytes { get; set; } = 5 * 1024 * 1024;
}

/// <summary>
/// Cache for the storefront's content reads. Every entry is tied to one change token, so a single
/// <see cref="Invalidate"/> after an admin save drops all of them at once (the home page uses banners, sections and settings).
/// </summary>
public interface IContentCache
{
    Task<T> GetOrCreateAsync<T>(string key, Func<Task<T>> factory);
    void Invalidate();
}

internal sealed class ContentCache(IMemoryCache cache, IOptions<ContentOptions> options) : IContentCache
{
    private const string Prefix = "content.";
    private readonly Lock _gate = new();
    private CancellationTokenSource _reset = new();

    public async Task<T> GetOrCreateAsync<T>(string key, Func<Task<T>> factory)
    {
        if (cache.TryGetValue(Prefix + key, out T? cached) && cached is not null) return cached;

        CancellationToken token;
        lock (_gate) token = _reset.Token;

        var value = await factory();
        using var entry = cache.CreateEntry(Prefix + key);
        entry.Value = value;
        entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(Math.Max(5, options.Value.CacheSeconds));
        entry.AddExpirationToken(new CancellationChangeToken(token));
        return value;
    }

    public void Invalidate()
    {
        CancellationTokenSource old;
        lock (_gate)
        {
            old = _reset;
            _reset = new CancellationTokenSource();
        }
        old.Cancel();
        old.Dispose();
    }
}

/// <summary>Validation and mapping shared by the content services.</summary>
internal static partial class ContentRules
{
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static DateTime? Utc(DateTime? value) =>
        value is { } v ? DateTime.SpecifyKind(v.Kind == DateTimeKind.Unspecified ? v : v.ToUniversalTime(), DateTimeKind.Utc) : null;

    /// <summary>
    /// A site path ("/collections/x", not "//host") or an absolute http(s) URL. Links may also be mailto:, tel: or
    /// https://wa.me/... Anything else (javascript:, data: ...) is rejected.
    /// </summary>
    public static bool IsSafeUrl(string? value, bool allowContactSchemes = false)
    {
        if (value is null) return true;
        if (value.Any(char.IsWhiteSpace) || value.Contains('\\')) return false;
        if (value.StartsWith('/')) return !value.StartsWith("//", StringComparison.Ordinal);
        if (allowContactSchemes && (value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || value.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)))
            return value.Length > 5;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
    }

    public static Error? CheckUrl(string? value, string what, bool link = false) =>
        IsSafeUrl(value, link)
            ? null
            : Error.Validation("Content.InvalidUrl", $"{what} must be a site path such as /collections/home-kitchen or a full https:// address.");

    public static bool IsColour(string? value) => value is null || ColourRegex().IsMatch(value);

    public static bool IsPlacement(string? value) => value is null || PlacementRegex().IsMatch(value);

    public static bool IsSlug(string value) => SlugRegex().IsMatch(value);

    public static bool IsIconKey(string? value) => value is null || IconRegex().IsMatch(value);

    public static bool IsPriceSource(string? value) => value is null || PriceSourceRegex().IsMatch(value);

    /// <summary>live, scheduled, expired or inactive.</summary>
    public static string State(bool isActive, DateTime? startsAt, DateTime? endsAt, DateTime now) =>
        !isActive ? "inactive"
        : startsAt is { } s && s > now ? "scheduled"
        : endsAt is { } e && e <= now ? "expired"
        : "live";

    public static JsonElement? ParseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static BannerResponse ToBanner(BannerRecord b, bool admin, DateTime now) => new()
    {
        Id = b.Id,
        Placement = b.Placement,
        Eyebrow = b.Eyebrow,
        Title = b.Title,
        AltTitle = b.AltTitle,
        Subtitle = b.Subtitle,
        ImageUrl = b.ImageUrl,
        MobileImageUrl = b.MobileImageUrl,
        ImageAlt = b.ImageAlt,
        LinkUrl = b.LinkUrl,
        CtaText = b.CtaText,
        SecondaryLinkUrl = b.SecondaryLinkUrl,
        SecondaryCtaText = b.SecondaryCtaText,
        Theme = b.Theme,
        AccentColour = b.AccentColour,
        PriceSource = b.PriceSource,
        SortOrder = b.SortOrder,
        Name = admin ? b.Name : null,
        IsActive = admin ? b.IsActive : null,
        StartsAt = admin ? b.StartsAt : null,
        EndsAt = admin ? b.EndsAt : null,
        State = admin ? State(b.IsActive, b.StartsAt, b.EndsAt, now) : null,
        UpdatedAt = admin ? b.UpdatedAt ?? b.CreatedAt : null,
        RowVersion = admin ? RowVersion.Encode(b.RowVer) : null,
    };

    public static HomeSectionItemResponse ToItem(HomeSectionItemRecord i) => new()
    {
        Id = i.Id,
        ItemType = i.ItemType,
        Title = i.Title,
        Subtitle = i.Subtitle,
        Body = i.Body,
        ImageUrl = i.ImageUrl,
        ImageAlt = i.ImageAlt,
        LinkUrl = i.LinkUrl,
        CtaText = i.CtaText,
        IconKey = i.IconKey,
        Colour = i.Colour,
        Variant = i.Variant,
        SortOrder = i.SortOrder,
        IsActive = i.IsActive,
    };

    public static HomeSectionResponse ToSection(HomeSectionRecord s, IEnumerable<HomeSectionItemRecord> items, IReadOnlyList<BannerResponse>? banners,
        bool admin, DateTime now) => new()
    {
        Id = s.Id,
        Type = s.Type,
        Eyebrow = s.Eyebrow,
        Title = s.Title,
        Subtitle = s.Subtitle,
        Body = s.Body,
        LinkUrl = s.LinkUrl,
        LinkText = s.LinkText,
        Placement = s.Placement,
        SourceRule = ParseJson(s.SourceRule),
        SortOrder = s.SortOrder,
        Items = items.OrderBy(i => i.SortOrder).ThenBy(i => i.Id).Select(ToItem).ToList(),
        Banners = banners,
        Name = admin ? s.Name : null,
        IsActive = admin ? s.IsActive : null,
        StartsAt = admin ? s.StartsAt : null,
        EndsAt = admin ? s.EndsAt : null,
        State = admin ? State(s.IsActive, s.StartsAt, s.EndsAt, now) : null,
        ItemCount = admin ? s.ItemCount : null,
        UpdatedAt = admin ? s.UpdatedAt ?? s.CreatedAt : null,
        RowVersion = admin ? RowVersion.Encode(s.RowVer) : null,
    };

    public static CmsPageResponse ToPage(CmsPageRecord p, bool admin) => new()
    {
        Id = p.Id,
        Slug = p.Slug,
        Title = p.Title,
        MetaDescription = p.MetaDescription,
        Body = p.Body,
        PageGroup = p.PageGroup,
        SortOrder = p.SortOrder,
        UpdatedAt = p.UpdatedAt ?? p.PublishedAt ?? p.CreatedAt,
        IsPublished = admin ? p.IsPublished : null,
        IsSystem = admin ? p.IsSystem : null,
        PublishedAt = admin ? p.PublishedAt : null,
        RowVersion = admin ? RowVersion.Encode(p.RowVer) : null,
    };

    public static PlatformSettingResponse ToSetting(PlatformSettingRecord s) => new()
    {
        Key = s.Key,
        Value = s.Value,
        ValueType = s.ValueType,
        Group = s.GroupName,
        Label = s.Label,
        Description = s.Description,
        IsPublic = s.IsPublic,
        SortOrder = s.SortOrder,
        UpdatedAt = s.UpdatedAt,
        RowVersion = RowVersion.Encode(s.RowVer),
    };

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColourRegex();

    [GeneratedRegex("^[a-z0-9._-]{3,40}$")]
    private static partial Regex PlacementRegex();

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SlugRegex();

    [GeneratedRegex("^[a-z0-9-]{1,40}$")]
    private static partial Regex IconRegex();

    [GeneratedRegex("^(category|product):[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex PriceSourceRegex();
}
