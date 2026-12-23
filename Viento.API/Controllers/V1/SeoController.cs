using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Services.Seo;

namespace Viento.API.Controllers.V1;

/// <summary>
/// Phase 8 SEO. The storefront (Vercel) rewrites /sitemap.xml to this endpoint, so crawlers see it on the shop domain.
/// </summary>
[Route(ApiRoutes.V1 + "/seo")]
[AllowAnonymous]
public sealed class SeoController(ISitemapService sitemap) : ApiControllerBase
{
    /// <summary>sitemap.xml: home, shop, categories, live products, seller shops and published CMS pages.</summary>
    [HttpGet("sitemap.xml")]
    [Produces("application/xml")]
    [ResponseCache(Duration = 3600, Location = ResponseCacheLocation.Any)]
    public async Task<IActionResult> Sitemap(CancellationToken cancellationToken) =>
        Content(await sitemap.GetSitemapXmlAsync(cancellationToken), "application/xml; charset=utf-8");
}
