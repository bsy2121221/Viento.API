using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Models.Content;
using Viento.Services.Content;

namespace Viento.API.Controllers.V1;

/// <summary>
/// Public storefront content managed by admins: the home page, banners, static pages and public settings.
/// Cached on the server for about a minute; admin changes clear the cache straight away.
/// </summary>
[Route(ApiRoutes.V1)]
[AllowAnonymous]
public sealed class ContentController(IContentService content, IPlatformSettings settings) : ApiControllerBase
{
    /// <summary>
    /// The home page: live sections in display order, each with its items and (hero, banner_pair, feature_banner) its
    /// live banners. Product rows carry a sourceRule; the storefront loads their products from GET products.
    /// </summary>
    [HttpGet("home")]
    [ProducesResponseType<HomePageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Home(CancellationToken cancellationToken) => Ok(await content.GetHomeAsync(cancellationToken));

    /// <summary>Live banners, optionally of one placement (e.g. home.promo).</summary>
    [HttpGet("banners")]
    [ProducesResponseType<IReadOnlyList<BannerResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Banners([FromQuery] string? placement, CancellationToken cancellationToken) =>
        Ok(await content.ListBannersAsync(placement, cancellationToken));

    /// <summary>Published pages without their text (for menus). group: info, policy or help.</summary>
    [HttpGet("pages")]
    [ProducesResponseType<IReadOnlyList<CmsPageResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Pages([FromQuery] string? group, CancellationToken cancellationToken) =>
        Ok(await content.ListPagesAsync(group, cancellationToken));

    /// <summary>A published page with its Markdown text, e.g. pages/shipping, pages/faq, pages/about.</summary>
    [HttpGet("pages/{slug}")]
    [ProducesResponseType<CmsPageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Page(string slug, CancellationToken cancellationToken) =>
        FromResult(await content.GetPageAsync(slug, cancellationToken));

    /// <summary>Public platform settings as key → value (support email/phone, announcement bar, WhatsApp, social links ...).</summary>
    [HttpGet("settings")]
    [ProducesResponseType<IReadOnlyDictionary<string, string>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Settings(CancellationToken cancellationToken) => Ok(await settings.GetPublicAsync(cancellationToken));
}
