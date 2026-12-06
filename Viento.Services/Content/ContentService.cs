using Viento.DataAccess.IRepositories.Content;
using Viento.Models.Common;
using Viento.Models.Content;

namespace Viento.Services.Content;

/// <summary>
/// The storefront's content reads: the home page, banners, CMS pages and public settings. Cached for
/// Content:CacheSeconds (60 s by default); any admin save clears the cache, so changes show up straight away.
/// Scheduling is applied when the cache entry is built, so a scheduled banner appears within one cache period.
/// </summary>
public interface IContentService
{
    Task<HomePageResponse> GetHomeAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BannerResponse>> ListBannersAsync(string? placement, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CmsPageResponse>> ListPagesAsync(string? pageGroup, CancellationToken cancellationToken = default);
    Task<Result<CmsPageResponse>> GetPageAsync(string slug, CancellationToken cancellationToken = default);
}

/// <summary>Platform settings for other modules and the storefront.</summary>
public interface IPlatformSettings
{
    /// <summary>Public settings as key → value (GET settings).</summary>
    Task<IReadOnlyDictionary<string, string>> GetPublicAsync(CancellationToken cancellationToken = default);

    /// <summary>Any setting (public or private), or null when the key does not exist. Cached like the storefront reads.</summary>
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);
}

internal sealed class ContentService(IContentRepository repository, IContentCache cache, IClock clock)
    : IContentService, IPlatformSettings
{
    private static readonly Error PageNotFound = Error.NotFound("Content.PageNotFound", "Page not found.");

    private DateTime Now => clock.UtcNow;

    public Task<HomePageResponse> GetHomeAsync(CancellationToken cancellationToken = default) =>
        cache.GetOrCreateAsync("home", async () =>
        {
            var now = Now;
            var data = await repository.ListSectionsAsync("home", now, cancellationToken);
            var banners = data.Sections.Any(s => HomeSectionTypes.UsesBanners.Contains(s.Type) && s.Placement is not null)
                ? await repository.ListBannersAsync(null, now, cancellationToken)
                : [];
            var byPlacement = banners
                .GroupBy(b => b.Placement, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<BannerResponse>)g.Select(b => ContentRules.ToBanner(b, false, now)).ToList(),
                    StringComparer.Ordinal);
            var items = data.Items.ToLookup(i => i.SectionId);

            var sections = new List<HomeSectionResponse>();
            foreach (var s in data.Sections)
            {
                IReadOnlyList<BannerResponse>? sectionBanners = null;
                if (HomeSectionTypes.UsesBanners.Contains(s.Type))
                {
                    sectionBanners = s.Placement is not null && byPlacement.TryGetValue(s.Placement, out var list) ? list : [];
                    // A banner block without a live banner draws nothing; leave it out (the hero can still use its scene).
                    if (sectionBanners.Count == 0 && s.Type != HomeSectionTypes.Hero) continue;
                }
                sections.Add(ContentRules.ToSection(s, items[s.Id], sectionBanners, admin: false, now));
            }

            return new HomePageResponse { Sections = sections, GeneratedAt = now };
        });

    public Task<IReadOnlyList<BannerResponse>> ListBannersAsync(string? placement, CancellationToken cancellationToken = default)
    {
        var key = ContentRules.Clean(placement)?.ToLowerInvariant();
        if (key is not null && !ContentRules.IsPlacement(key)) return Task.FromResult<IReadOnlyList<BannerResponse>>([]);

        return cache.GetOrCreateAsync("banners." + (key ?? "*"), async () =>
        {
            var now = Now;
            var list = await repository.ListBannersAsync(key, now, cancellationToken);
            return (IReadOnlyList<BannerResponse>)list.Select(b => ContentRules.ToBanner(b, false, now)).ToList();
        });
    }

    public Task<IReadOnlyList<CmsPageResponse>> ListPagesAsync(string? pageGroup, CancellationToken cancellationToken = default)
    {
        var group = ContentRules.Clean(pageGroup)?.ToLowerInvariant();
        if (group is not null && !PageGroups.All.Contains(group)) return Task.FromResult<IReadOnlyList<CmsPageResponse>>([]);

        return cache.GetOrCreateAsync("pages." + (group ?? "*"), async () =>
            (IReadOnlyList<CmsPageResponse>)(await repository.ListPagesAsync(true, group, cancellationToken))
                .Select(p => ContentRules.ToPage(p, false)).ToList());
    }

    public async Task<Result<CmsPageResponse>> GetPageAsync(string slug, CancellationToken cancellationToken = default)
    {
        var key = (slug ?? string.Empty).Trim().ToLowerInvariant();
        if (key.Length is < 2 or > 80 || !ContentRules.IsSlug(key)) return PageNotFound;

        // Missing pages are not cached (null), so a page published a moment ago is found at once.
        var page = await cache.GetOrCreateAsync<CmsPageResponse?>("page." + key, async () =>
        {
            var record = await repository.GetPageAsync(null, key, publishedOnly: true, cancellationToken);
            return record is null ? null : ContentRules.ToPage(record, false);
        });
        return page is null ? PageNotFound : page;
    }

    public Task<IReadOnlyDictionary<string, string>> GetPublicAsync(CancellationToken cancellationToken = default) =>
        cache.GetOrCreateAsync("settings.public", async () =>
            (IReadOnlyDictionary<string, string>)(await repository.ListSettingsAsync(true, cancellationToken))
                .ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal));

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var all = await cache.GetOrCreateAsync("settings.all", async () =>
            (IReadOnlyDictionary<string, string>)(await repository.ListSettingsAsync(false, cancellationToken))
                .ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal));
        return all.TryGetValue(key, out var value) ? value : null;
    }
}
