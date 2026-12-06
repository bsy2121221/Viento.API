using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Content;
using Viento.Services.Content;
using Viento.Services.Sellers;

namespace Viento.API.Controllers.V1.Admin;

/// <summary>Storefront banners. Needs content.manage (sign in again after running Phase6_Deploy.sql).</summary>
[Route(ApiRoutes.V1 + "/admin/banners")]
[Authorize(Policy = Policies.ContentManage)]
public sealed class AdminBannersController(IContentAdminService content, ICurrentUser currentUser) : ApiControllerBase
{
    private const long MaxImageRequestBytes = 6 * 1024 * 1024;

    /// <summary>Every banner (live, scheduled, expired and inactive), optionally of one placement.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<BannerResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] string? placement, CancellationToken cancellationToken) =>
        Ok(await content.ListBannersAsync(placement, cancellationToken));

    [HttpGet("{id:int}")]
    [ProducesResponseType<BannerResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken) => FromResult(await content.GetBannerAsync(id, cancellationToken));

    /// <summary>Example: { "placement": "home.promo", "name": "Diwali", "title": "Diwali deals", "imageUrl": "/images/x.jpg", "linkUrl": "/products", "ctaText": "Shop now", "theme": "photo" }</summary>
    [HttpPost]
    [ProducesResponseType<BannerResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Create([FromBody] SaveBannerRequest request, CancellationToken cancellationToken) =>
        FromResult(await content.SaveBannerAsync(currentUser.RequiredUserId, null, request, cancellationToken));

    /// <summary>Replaces the banner (send rowVersion from the last GET).</summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType<BannerResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(int id, [FromBody] SaveBannerRequest request, CancellationToken cancellationToken) =>
        FromResult(await content.SaveBannerAsync(currentUser.RequiredUserId, id, request, cancellationToken));

    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken) => FromResult(await content.DeleteBannerAsync(id, cancellationToken));

    /// <summary>Uploads a banner or home page picture (JPG, PNG or WebP, up to 5 MB). Returns its public URL.</summary>
    [HttpPost("images")]
    [RequestSizeLimit(MaxImageRequestBytes)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<ContentImageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadImage(IFormFile file, CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        return FromResult(await content.UploadImageAsync(new UploadedFile(stream, file.FileName, file.Length), "banners", cancellationToken));
    }
}

/// <summary>The blocks of the home page, their order and their entries. Needs content.manage.</summary>
[Route(ApiRoutes.V1 + "/admin/home-sections")]
[Authorize(Policy = Policies.ContentManage)]
public sealed class AdminHomeSectionsController(IContentAdminService content, ICurrentUser currentUser) : ApiControllerBase
{
    /// <summary>Every section in page order, with its entries.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<HomeSectionResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await content.ListSectionsAsync(cancellationToken));

    [HttpGet("{id:int}")]
    [ProducesResponseType<HomeSectionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken) => FromResult(await content.GetSectionAsync(id, cancellationToken));

    /// <summary>Adds a section (at the end of the page unless sortOrder is given) with its entries.</summary>
    /// <remarks>Example: { "type": "product_row", "name": "Kitchen picks", "title": "Kitchen picks", "sourceRule": { "category": "home-kitchen", "sort": "discount", "limit": 6 } }</remarks>
    [HttpPost]
    [ProducesResponseType<HomeSectionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Create([FromBody] SaveHomeSectionRequest request, CancellationToken cancellationToken) =>
        FromResult(await content.SaveSectionAsync(currentUser.RequiredUserId, null, request, cancellationToken));

    /// <summary>Replaces the section and its entry list (send rowVersion from the last GET).</summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType<HomeSectionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(int id, [FromBody] SaveHomeSectionRequest request, CancellationToken cancellationToken) =>
        FromResult(await content.SaveSectionAsync(currentUser.RequiredUserId, id, request, cancellationToken));

    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken) => FromResult(await content.DeleteSectionAsync(id, cancellationToken));

    /// <summary>New order of the page: every section id exactly once. Returns the sections in the new order.</summary>
    [HttpPut("order")]
    [ProducesResponseType<IReadOnlyList<HomeSectionResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reorder([FromBody] ReorderHomeSectionsRequest request, CancellationToken cancellationToken) =>
        FromResult(await content.ReorderSectionsAsync(currentUser.RequiredUserId, request, cancellationToken));
}

/// <summary>Static pages (About, policies, FAQ ...). Needs content.manage.</summary>
[Route(ApiRoutes.V1 + "/admin/pages")]
[Authorize(Policy = Policies.ContentManage)]
public sealed class AdminPagesController(IContentAdminService content, ICurrentUser currentUser) : ApiControllerBase
{
    /// <summary>Every page (published or not) without its text.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<CmsPageResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await content.ListPagesAsync(cancellationToken));

    [HttpGet("{id:int}")]
    [ProducesResponseType<CmsPageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken) => FromResult(await content.GetPageAsync(id, cancellationToken));

    /// <summary>Example: { "slug": "gift-cards", "title": "Gift cards", "body": "## How it works\n...", "pageGroup": "help", "isPublished": true }</summary>
    [HttpPost]
    [ProducesResponseType<CmsPageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Create([FromBody] SavePageRequest request, CancellationToken cancellationToken) =>
        FromResult(await content.SavePageAsync(currentUser.RequiredUserId, null, request, cancellationToken));

    [HttpPut("{id:int}")]
    [ProducesResponseType<CmsPageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(int id, [FromBody] SavePageRequest request, CancellationToken cancellationToken) =>
        FromResult(await content.SavePageAsync(currentUser.RequiredUserId, id, request, cancellationToken));

    /// <summary>Deletes a page. Pages linked from the footer (system pages) can only be unpublished.</summary>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken) => FromResult(await content.DeletePageAsync(id, cancellationToken));
}

/// <summary>Platform settings (public and private). Needs settings.manage (super admins by default).</summary>
[Route(ApiRoutes.V1 + "/admin/settings")]
[Authorize(Policy = Policies.SettingsManage)]
public sealed class AdminSettingsController(IContentAdminService content, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<PlatformSettingResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await content.ListSettingsAsync(cancellationToken));

    /// <summary>Saves several settings at once (all or nothing). Example: { "settings": [ { "key": "support.phone", "value": "+91 80000 00000", "rowVersion": "..." } ] }</summary>
    [HttpPut]
    [ProducesResponseType<IReadOnlyList<PlatformSettingResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromBody] UpdateSettingsRequest request, CancellationToken cancellationToken) =>
        FromResult(await content.UpdateSettingsAsync(currentUser.RequiredUserId, request, cancellationToken));
}
