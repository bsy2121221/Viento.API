using System.Security;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.Models.Catalog;
using Viento.Services.Catalog;
using Viento.Services.Content;
using Viento.Services.Notifications;

namespace Viento.Services.Seo;

/// <summary>Bound from the "Seo" section. Phase 8.</summary>
public sealed class SeoOptions
{
    public const string SectionName = "Seo";

    /// <summary>Preferred storefront address used in the sitemap, e.g. https://vientobazar.com. Empty = Notifications:PublicBaseUrl.</summary>
    public string SiteBaseUrl { get; set; } = string.Empty;

    /// <summary>How long the generated sitemap is kept in memory.</summary>
    public int SitemapCacheMinutes { get; set; } = 60;

    /// <summary>Safety cap on product URLs (one sitemap file allows 50,000).</summary>
    public int MaxProducts { get; set; } = 45000;
}

public interface ISitemapService
{
    /// <summary>sitemap.xml for the storefront: static pages, categories, live products, seller shops and CMS pages.</summary>
    Task<string> GetSitemapXmlAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Read-only: uses the same public storefront/content services as the website, so only what a visitor can already
/// see is listed. The result is cached (Seo:SitemapCacheMinutes) so crawlers do not load the database.
/// </summary>
internal sealed class SitemapService(
    IStorefrontService storefront,
    IContentService content,
    IMemoryCache cache,
    IOptions<SeoOptions> seoOptions,
    IOptions<NotificationOptions> notificationOptions,
    ILogger<SitemapService> logger) : ISitemapService
{
    private const string CacheKey = "seo:sitemap";
    private const int PageSize = StorefrontService.MaxPageSize;

    // Public storefront pages that always exist (see App.tsx). "/about" is the CMS page with slug "about".
    private static readonly (string Path, string Frequency, string Priority)[] StaticPages =
    [
        ("/", "daily", "1.0"),
        ("/products", "daily", "0.9"),
        ("/about", "monthly", "0.4"),
        ("/contact", "monthly", "0.4"),
        ("/sell", "monthly", "0.5"),
        ("/help", "monthly", "0.4"),
    ];

    public async Task<string> GetSitemapXmlAsync(CancellationToken cancellationToken = default)
    {
        if (cache.TryGetValue(CacheKey, out string? cached) && cached is not null) return cached;

        var (xml, complete) = await BuildAsync(cancellationToken);
        // A partial sitemap (a section failed, e.g. the database was busy) is kept only briefly.
        var minutes = complete ? Math.Max(1, seoOptions.Value.SitemapCacheMinutes) : 2;
        cache.Set(CacheKey, xml, TimeSpan.FromMinutes(minutes));
        return xml;
    }

    private async Task<(string Xml, bool Complete)> BuildAsync(CancellationToken cancellationToken)
    {
        var baseUrl = (string.IsNullOrWhiteSpace(seoOptions.Value.SiteBaseUrl)
            ? notificationOptions.Value.PublicBaseUrl
            : seoOptions.Value.SiteBaseUrl).TrimEnd('/');

        var sb = new StringBuilder(64 * 1024);
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        sb.Append("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var complete = true;

        void Add(string path, DateTime? lastModified, string frequency, string priority)
        {
            if (!seen.Add(path)) return;
            sb.Append("  <url><loc>").Append(SecurityElement.Escape(baseUrl + path)).Append("</loc>");
            if (lastModified is { } d) sb.Append("<lastmod>").Append(d.ToString("yyyy-MM-dd")).Append("</lastmod>");
            sb.Append("<changefreq>").Append(frequency).Append("</changefreq>");
            sb.Append("<priority>").Append(priority).Append("</priority></url>\n");
        }

        foreach (var (path, frequency, priority) in StaticPages) Add(path, null, frequency, priority);

        // Each section is independent: a failure in one is logged and the rest of the sitemap is still returned.
        complete &= await Section("categories", async () =>
        {
            foreach (var c in await storefront.GetCategoriesAsync(cancellationToken))
                if (c.IsActive && c.LiveProductCount > 0) Add($"/collections/{Uri.EscapeDataString(c.Slug)}", null, "daily", "0.8");
        });

        complete &= await Section("products", async () =>
        {
            var max = Math.Max(0, seoOptions.Value.MaxProducts);
            var count = 0;
            for (var page = 1; count < max; page++)
            {
                var result = await storefront.SearchAsync(new ProductSearchQuery { Page = page, PageSize = PageSize, Sort = "newest" }, cancellationToken);
                if (result.IsFailure || result.Value.Items.Count == 0) break;
                foreach (var p in result.Value.Items)
                {
                    if (count++ >= max) break;
                    Add($"/products/{Uri.EscapeDataString(p.Slug)}", null, "weekly", "0.7");
                }
                if (!result.Value.HasNextPage) break;
            }
        });

        complete &= await Section("sellers", async () =>
        {
            foreach (var s in await storefront.GetSellersAsync(100, cancellationToken))
                Add($"/sellers/{Uri.EscapeDataString(s.Slug)}", null, "weekly", "0.5");
        });

        complete &= await Section("pages", async () =>
        {
            foreach (var p in await content.ListPagesAsync(null, cancellationToken))
            {
                var path = p.Slug.Equals("about", StringComparison.OrdinalIgnoreCase) ? "/about"
                    : p.PageGroup == "policy" ? $"/policies/{Uri.EscapeDataString(p.Slug)}"
                    : $"/pages/{Uri.EscapeDataString(p.Slug)}";
                Add(path, p.UpdatedAt ?? p.PublishedAt, "monthly", "0.3");
            }
        });

        sb.Append("</urlset>\n");
        return (sb.ToString(), complete);
    }

    private async Task<bool> Section(string name, Func<Task> build)
    {
        try { await build(); return true; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sitemap section {Section} skipped.", name);
            return false;
        }
    }
}
