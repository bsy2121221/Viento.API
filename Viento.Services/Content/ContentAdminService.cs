using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories.Content;
using Viento.Models.Common;
using Viento.Models.Content;
using Viento.Services.Infrastructure.Storage;
using Viento.Services.People;
using Viento.Services.Sellers;

namespace Viento.Services.Content;

/// <summary>
/// Admin management of the storefront content: banners (content.manage), home page sections (content.manage), CMS
/// pages (content.manage) and platform settings (settings.manage). Every save clears the storefront content cache.
/// </summary>
public interface IContentAdminService
{
    Task<IReadOnlyList<BannerResponse>> ListBannersAsync(string? placement, CancellationToken cancellationToken = default);
    Task<Result<BannerResponse>> GetBannerAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<BannerResponse>> SaveBannerAsync(long userId, int? id, SaveBannerRequest request, CancellationToken cancellationToken = default);
    Task<Result> DeleteBannerAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<ContentImageResponse>> UploadImageAsync(UploadedFile file, string folder, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<HomeSectionResponse>> ListSectionsAsync(CancellationToken cancellationToken = default);
    Task<Result<HomeSectionResponse>> GetSectionAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<HomeSectionResponse>> SaveSectionAsync(long userId, int? id, SaveHomeSectionRequest request, CancellationToken cancellationToken = default);
    Task<Result> DeleteSectionAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<HomeSectionResponse>>> ReorderSectionsAsync(long userId, ReorderHomeSectionsRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CmsPageResponse>> ListPagesAsync(CancellationToken cancellationToken = default);
    Task<Result<CmsPageResponse>> GetPageAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<CmsPageResponse>> SavePageAsync(long userId, int? id, SavePageRequest request, CancellationToken cancellationToken = default);
    Task<Result> DeletePageAsync(int id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PlatformSettingResponse>> ListSettingsAsync(CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<PlatformSettingResponse>>> UpdateSettingsAsync(long userId, UpdateSettingsRequest request, CancellationToken cancellationToken = default);
}

internal sealed class ContentAdminService(
    IContentRepository repository,
    IContentCache cache,
    IUnitOfWork unitOfWork,
    IFileStorage storage,
    IClock clock,
    IOptions<ContentOptions> options) : IContentAdminService
{
    private const string HomePage = "home";
    private const int MaxItems = 40;

    private static readonly Error BannerNotFound = Error.NotFound("Content.BannerNotFound", "Banner not found.");
    private static readonly Error SectionNotFound = Error.NotFound("Content.SectionNotFound", "Home section not found.");
    private static readonly Error PageNotFound = Error.NotFound("Content.PageNotFound", "Page not found.");

    private readonly ContentOptions _options = options.Value;

    // ---------------------------------------------------------------- Banners

    public async Task<IReadOnlyList<BannerResponse>> ListBannersAsync(string? placement, CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var list = await repository.ListBannersAsync(ContentRules.Clean(placement)?.ToLowerInvariant(), null, cancellationToken);
        return list.Select(b => ContentRules.ToBanner(b, true, now)).ToList();
    }

    public async Task<Result<BannerResponse>> GetBannerAsync(int id, CancellationToken cancellationToken = default)
    {
        var banner = await repository.GetBannerAsync(id, cancellationToken);
        return banner is null ? BannerNotFound : ContentRules.ToBanner(banner, true, clock.UtcNow);
    }

    public async Task<Result<BannerResponse>> SaveBannerAsync(long userId, int? id, SaveBannerRequest r, CancellationToken cancellationToken = default)
    {
        var placement = (r.Placement ?? string.Empty).Trim().ToLowerInvariant();
        if (!ContentRules.IsPlacement(placement))
            return Error.Validation("Content.InvalidPlacement", "Use 3 to 40 lower-case letters, digits, dots or hyphens for the placement, e.g. home.promo.");

        var theme = (r.Theme ?? "dark").Trim().ToLowerInvariant();
        if (!BannerThemes.All.Contains(theme))
            return Error.Validation("Content.InvalidTheme", "Choose the dark, light, photo or cut-out style.");

        var accent = ContentRules.Clean(r.AccentColour)?.ToLowerInvariant();
        if (!ContentRules.IsColour(accent)) return Error.Validation("Content.InvalidColour", "Enter the colour as #rrggbb.");

        var priceSource = ContentRules.Clean(r.PriceSource)?.ToLowerInvariant();
        if (!ContentRules.IsPriceSource(priceSource))
            return Error.Validation("Content.InvalidPriceSource", "The price source must be category:<slug> or product:<slug>.");

        var image = ContentRules.Clean(r.ImageUrl);
        var mobileImage = ContentRules.Clean(r.MobileImageUrl);
        var link = ContentRules.Clean(r.LinkUrl);
        var secondaryLink = ContentRules.Clean(r.SecondaryLinkUrl);
        var urlError = ContentRules.CheckUrl(image, "The picture") ?? ContentRules.CheckUrl(mobileImage, "The mobile picture")
            ?? ContentRules.CheckUrl(link, "The link", link: true) ?? ContentRules.CheckUrl(secondaryLink, "The second link", link: true);
        if (urlError is not null) return urlError;

        var startsAt = ContentRules.Utc(r.StartsAt);
        var endsAt = ContentRules.Utc(r.EndsAt);
        if (startsAt is not null && endsAt is not null && endsAt <= startsAt)
            return Error.Validation("Content.InvalidSchedule", "The end date must be after the start date.");

        var write = new BannerWrite(
            id,
            placement,
            r.Name.Trim(),
            ContentRules.Clean(r.Eyebrow),
            r.Title.Trim(),
            ContentRules.Clean(r.AltTitle),
            ContentRules.Clean(r.Subtitle),
            image,
            mobileImage,
            ContentRules.Clean(r.ImageAlt),
            link,
            ContentRules.Clean(r.CtaText),
            secondaryLink,
            ContentRules.Clean(r.SecondaryCtaText),
            theme,
            accent,
            priceSource,
            r.SortOrder,
            startsAt,
            endsAt,
            r.IsActive,
            id is null ? null : RowVersion.Decode(r.RowVersion));

        var savedId = await repository.SaveBannerAsync(write, userId, cancellationToken);
        cache.Invalidate();
        return await GetBannerAsync(savedId, cancellationToken);
    }

    public async Task<Result> DeleteBannerAsync(int id, CancellationToken cancellationToken = default)
    {
        await repository.DeleteBannerAsync(id, cancellationToken);
        cache.Invalidate();
        return Result.Success();
    }

    public async Task<Result<ContentImageResponse>> UploadImageAsync(UploadedFile file, string folder, CancellationToken cancellationToken = default)
    {
        var maxMb = _options.MaxImageBytes / (1024 * 1024);
        if (file.Length <= 0) return Error.Validation("Content.EmptyFile", "The file is empty.");
        if (file.Length > _options.MaxImageBytes) return Error.Validation("Content.FileTooLarge", $"The picture is too large. The limit is {maxMb} MB.");

        using var buffer = new MemoryStream((int)file.Length);
        await file.Content.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length > _options.MaxImageBytes) return Error.Validation("Content.FileTooLarge", $"The picture is too large. The limit is {maxMb} MB.");

        var bytes = buffer.ToArray();
        var contentType = UploadInspector.Sniff(bytes.AsSpan(0, Math.Min(bytes.Length, 16)));
        if (contentType is null or UploadInspector.Pdf)
            return Error.Validation("Content.InvalidImage", "Upload a JPG, PNG or WebP picture.");

        await using var stream = new MemoryStream(bytes);
        var stored = await storage.SaveAsync(stream, "picture" + UploadInspector.Extension(contentType), contentType, folder,
            FileVisibility.Public, cancellationToken);
        return new ContentImageResponse { Url = stored.PublicUrl ?? string.Empty, Key = stored.Key };
    }

    // ---------------------------------------------------------------- Home sections

    public async Task<IReadOnlyList<HomeSectionResponse>> ListSectionsAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var data = await repository.ListSectionsAsync(HomePage, null, cancellationToken);
        var items = data.Items.ToLookup(i => i.SectionId);
        return data.Sections.Select(s => ContentRules.ToSection(s, items[s.Id], null, admin: true, now)).ToList();
    }

    public async Task<Result<HomeSectionResponse>> GetSectionAsync(int id, CancellationToken cancellationToken = default)
    {
        var data = await repository.GetSectionAsync(id, cancellationToken);
        return data is { } d ? ContentRules.ToSection(d.Section, d.Items, null, admin: true, clock.UtcNow) : SectionNotFound;
    }

    public async Task<Result<HomeSectionResponse>> SaveSectionAsync(long userId, int? id, SaveHomeSectionRequest r,
        CancellationToken cancellationToken = default)
    {
        var type = (r.Type ?? string.Empty).Trim().ToLowerInvariant();
        if (!HomeSectionTypes.All.Contains(type)) return Error.Validation("Content.InvalidSectionType", "Choose a section type from the list.");

        var placement = ContentRules.Clean(r.Placement)?.ToLowerInvariant();
        if (!ContentRules.IsPlacement(placement))
            return Error.Validation("Content.InvalidPlacement", "Use 3 to 40 lower-case letters, digits, dots or hyphens for the placement, e.g. home.promo.");
        if (HomeSectionTypes.UsesBanners.Contains(type) && placement is null)
            return Error.Validation("Content.PlacementRequired", "Choose the banner placement this section shows.");

        string? sourceRule = null;
        if (r.SourceRule is { } rule && rule.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            if (rule.ValueKind != JsonValueKind.Object)
                return Error.Validation("Content.InvalidSourceRule", "The product rule must be a JSON object, e.g. { \"sort\": \"newest\", \"limit\": 6 }.");
            sourceRule = rule.GetRawText();
            if (sourceRule.Length > 1000) return Error.Validation("Content.InvalidSourceRule", "The product rule is too long.");
        }

        var link = ContentRules.Clean(r.LinkUrl);
        if (ContentRules.CheckUrl(link, "The link", link: true) is { } linkError) return linkError;

        var startsAt = ContentRules.Utc(r.StartsAt);
        var endsAt = ContentRules.Utc(r.EndsAt);
        if (startsAt is not null && endsAt is not null && endsAt <= startsAt)
            return Error.Validation("Content.InvalidSchedule", "The end date must be after the start date.");

        var inputs = r.Items ?? [];
        if (inputs.Count > MaxItems) return Error.Validation("Content.TooManyItems", $"A section can have at most {MaxItems} entries.");

        var items = new List<HomeSectionItemWrite>(inputs.Count);
        for (var i = 0; i < inputs.Count; i++)
        {
            var it = inputs[i];
            var itemType = (it.ItemType ?? string.Empty).Trim().ToLowerInvariant();
            var n = i + 1;
            if (!HomeSectionItemTypes.All.Contains(itemType))
                return Error.Validation("Content.InvalidItemType", $"Entry {n}: choose a valid entry type.");
            var icon = ContentRules.Clean(it.IconKey)?.ToLowerInvariant();
            if (!ContentRules.IsIconKey(icon)) return Error.Validation("Content.InvalidIcon", $"Entry {n}: the icon name is not valid.");
            var colour = ContentRules.Clean(it.Colour)?.ToLowerInvariant();
            if (!ContentRules.IsColour(colour)) return Error.Validation("Content.InvalidColour", $"Entry {n}: enter the colour as #rrggbb.");
            var image = ContentRules.Clean(it.ImageUrl);
            var itemLink = ContentRules.Clean(it.LinkUrl);
            if (ContentRules.CheckUrl(image, $"Entry {n}: the picture") is { } imageError) return imageError;
            if (ContentRules.CheckUrl(itemLink, $"Entry {n}: the link", link: true) is { } itemLinkError) return itemLinkError;
            var variant = ContentRules.Clean(it.Variant)?.ToLowerInvariant();
            if (variant is not null && !ContentRules.IsIconKey(variant))
                return Error.Validation("Content.InvalidVariant", $"Entry {n}: the style name is not valid.");

            items.Add(new HomeSectionItemWrite(
                n,
                itemType,
                ContentRules.Clean(it.Title),
                ContentRules.Clean(it.Subtitle),
                ContentRules.Clean(it.Body),
                image,
                ContentRules.Clean(it.ImageAlt),
                itemLink,
                ContentRules.Clean(it.CtaText),
                icon,
                colour,
                variant,
                it.IsActive));
        }

        var write = new HomeSectionWrite(
            id,
            HomePage,
            type,
            r.Name.Trim(),
            ContentRules.Clean(r.Eyebrow),
            ContentRules.Clean(r.Title),
            ContentRules.Clean(r.Subtitle),
            ContentRules.Clean(r.Body),
            link,
            ContentRules.Clean(r.LinkText),
            placement,
            sourceRule,
            r.SortOrder,
            r.IsActive,
            startsAt,
            endsAt,
            items,
            id is null ? null : RowVersion.Decode(r.RowVersion));

        var savedId = await repository.SaveSectionAsync(write, userId, cancellationToken);
        cache.Invalidate();
        return await GetSectionAsync(savedId, cancellationToken);
    }

    public async Task<Result> DeleteSectionAsync(int id, CancellationToken cancellationToken = default)
    {
        await repository.DeleteSectionAsync(id, cancellationToken);
        cache.Invalidate();
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<HomeSectionResponse>>> ReorderSectionsAsync(long userId, ReorderHomeSectionsRequest request,
        CancellationToken cancellationToken = default)
    {
        var ids = request.SectionIds ?? [];
        if (ids.Count == 0 || ids.Distinct().Count() != ids.Count)
            return Error.Validation("Content.InvalidOrder", "List every section exactly once.");

        await repository.ReorderSectionsAsync(HomePage, ids, userId, cancellationToken);
        cache.Invalidate();
        return Result.Success(await ListSectionsAsync(cancellationToken));
    }

    // ---------------------------------------------------------------- Pages

    public async Task<IReadOnlyList<CmsPageResponse>> ListPagesAsync(CancellationToken cancellationToken = default) =>
        (await repository.ListPagesAsync(false, null, cancellationToken)).Select(p => ContentRules.ToPage(p, true)).ToList();

    public async Task<Result<CmsPageResponse>> GetPageAsync(int id, CancellationToken cancellationToken = default)
    {
        var page = await repository.GetPageAsync(id, null, publishedOnly: false, cancellationToken);
        return page is null ? PageNotFound : ContentRules.ToPage(page, true);
    }

    public async Task<Result<CmsPageResponse>> SavePageAsync(long userId, int? id, SavePageRequest r, CancellationToken cancellationToken = default)
    {
        var slug = (r.Slug ?? string.Empty).Trim().ToLowerInvariant();
        if (slug.Length is < 2 or > 80 || !ContentRules.IsSlug(slug))
            return Error.Validation("Content.InvalidSlug", "Use lower-case letters, digits and single hyphens for the page address, e.g. shipping-policy.");

        var group = (r.PageGroup ?? "info").Trim().ToLowerInvariant();
        if (!PageGroups.All.Contains(group)) return Error.Validation("Content.InvalidPageGroup", "Choose the info, policy or help group.");

        var body = (r.Body ?? string.Empty).Replace("\r\n", "\n").Trim();
        if (body.Length == 0) return Error.Validation("Content.EmptyBody", "Write the page text.");

        var write = new CmsPageWrite(id, slug, r.Title.Trim(), ContentRules.Clean(r.MetaDescription), body, group, r.SortOrder, r.IsPublished,
            id is null ? null : RowVersion.Decode(r.RowVersion));

        var savedId = await repository.SavePageAsync(write, userId, cancellationToken);
        cache.Invalidate();
        return await GetPageAsync(savedId, cancellationToken);
    }

    public async Task<Result> DeletePageAsync(int id, CancellationToken cancellationToken = default)
    {
        await repository.DeletePageAsync(id, cancellationToken);
        cache.Invalidate();
        return Result.Success();
    }

    // ---------------------------------------------------------------- Settings

    public async Task<IReadOnlyList<PlatformSettingResponse>> ListSettingsAsync(CancellationToken cancellationToken = default) =>
        (await repository.ListSettingsAsync(false, cancellationToken)).Select(ContentRules.ToSetting).ToList();

    public async Task<Result<IReadOnlyList<PlatformSettingResponse>>> UpdateSettingsAsync(long userId, UpdateSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        var inputs = request.Settings ?? [];
        if (inputs.Count == 0) return Error.Validation("Content.NothingToSave", "Change at least one setting.");
        if (inputs.Select(s => s.Key).Distinct(StringComparer.Ordinal).Count() != inputs.Count)
            return Error.Validation("Content.DuplicateSetting", "Each setting can be changed once per save.");

        var existing = (await repository.ListSettingsAsync(false, cancellationToken)).ToDictionary(s => s.Key, StringComparer.Ordinal);
        var values = new List<(string Key, string Value, byte[]? RowVer)>(inputs.Count);
        foreach (var input in inputs)
        {
            if (!existing.TryGetValue(input.Key, out var setting))
                return Error.NotFound("Content.SettingNotFound", $"Setting '{input.Key}' not found.");
            var value = Normalise(setting, input.Value, out var error);
            if (error is not null) return error;
            values.Add((setting.Key, value!, RowVersion.Decode(input.RowVersion)));
        }

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            foreach (var (key, value, rowVer) in values)
                await repository.UpdateSettingAsync(key, value, rowVer, userId, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        cache.Invalidate();
        return Result.Success(await ListSettingsAsync(cancellationToken));
    }

    /// <summary>Checks and tidies a value for its type. Empty is allowed for every type except bool and int.</summary>
    private static string? Normalise(PlatformSettingRecord setting, string? input, out Error? error)
    {
        error = null;
        var value = (input ?? string.Empty).Replace("\r\n", "\n");
        value = setting.ValueType == "multiline"
            ? string.Join("\n", value.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
            : value.Trim();
        if (value.Length > 2000)
        {
            error = Error.Validation("Content.SettingTooLong", $"{setting.Label}: use at most 2000 characters.");
            return null;
        }

        switch (setting.ValueType)
        {
            case "bool":
                if (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("false", StringComparison.OrdinalIgnoreCase))
                    return value.ToLowerInvariant();
                error = Error.Validation("Content.InvalidSetting", $"{setting.Label}: choose yes or no.");
                return null;
            case "int":
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)) return number.ToString(CultureInfo.InvariantCulture);
                error = Error.Validation("Content.InvalidSetting", $"{setting.Label}: enter a whole number.");
                return null;
            case "url" when value.Length > 0:
                if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
                    return value;
                error = Error.Validation("Content.InvalidSetting", $"{setting.Label}: enter a full https:// address.");
                return null;
            case "email" when value.Length > 0:
                if (MailAddress.TryCreate(value, out var mail) && mail.Address == value && value.Contains('.')) return value;
                error = Error.Validation("Content.InvalidSetting", $"{setting.Label}: enter a valid email address.");
                return null;
            case "phone" when value.Length > 0:
                if (value.Length <= 40 && value.Any(char.IsDigit) && value.All(c => char.IsDigit(c) || c is ' ' or '+' or '-' or '(' or ')' or '.' || char.IsLetter(c)))
                    return value;
                error = Error.Validation("Content.InvalidSetting", $"{setting.Label}: enter a valid phone number.");
                return null;
            default:
                return value;
        }
    }
}
