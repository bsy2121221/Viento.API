using Dapper;
using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.Content;
using Viento.Models.Content;

namespace Viento.DataAccess.Repositories.Content;

internal sealed class ContentRepository(IStoredProcedureExecutor sp) : IContentRepository
{
    // ---------------------------------------------------------------- Banners

    public Task<IReadOnlyList<BannerRecord>> ListBannersAsync(string? placement, DateTime? activeAt, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<BannerRecord>("[content].[usp_Banner_List]", new { Placement = placement, ActiveAt = activeAt }, cancellationToken);

    public Task<BannerRecord?> GetBannerAsync(int id, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<BannerRecord>("[content].[usp_Banner_Get]", new { Id = id }, cancellationToken);

    public async Task<int> SaveBannerAsync(BannerWrite v, long userId, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[content].[usp_Banner_Save]", new
        {
            v.Id,
            v.Placement,
            v.Name,
            v.Eyebrow,
            v.Title,
            v.AltTitle,
            v.Subtitle,
            v.ImageUrl,
            v.MobileImageUrl,
            v.ImageAlt,
            v.LinkUrl,
            v.CtaText,
            v.SecondaryLinkUrl,
            v.SecondaryCtaText,
            v.Theme,
            v.AccentColour,
            v.PriceSource,
            v.SortOrder,
            v.StartsAt,
            v.EndsAt,
            v.IsActive,
            v.RowVer,
            UserId = userId,
        }, cancellationToken);

    public Task DeleteBannerAsync(int id, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[content].[usp_Banner_Delete]", new { Id = id }, cancellationToken);

    // ---------------------------------------------------------------- Home sections

    public Task<HomeSectionsData> ListSectionsAsync(string page, DateTime? activeAt, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[content].[usp_HomeSection_List]", new { Page = page, ActiveAt = activeAt }, async grid =>
            new HomeSectionsData(
                (await grid.ReadAsync<HomeSectionRecord>()).AsList(),
                (await grid.ReadAsync<HomeSectionItemRecord>()).AsList()), cancellationToken);

    public Task<(HomeSectionRecord Section, IReadOnlyList<HomeSectionItemRecord> Items)?> GetSectionAsync(int id,
        CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync<(HomeSectionRecord, IReadOnlyList<HomeSectionItemRecord>)?>("[content].[usp_HomeSection_Get]", new { Id = id },
            async grid =>
            {
                var section = await grid.ReadSingleOrDefaultAsync<HomeSectionRecord>();
                IReadOnlyList<HomeSectionItemRecord> items = (await grid.ReadAsync<HomeSectionItemRecord>()).AsList();
                return section is null ? null : (section, items);
            }, cancellationToken);

    public async Task<int> SaveSectionAsync(HomeSectionWrite v, long userId, CancellationToken cancellationToken = default)
    {
        var items = Tvp.Create("[content].[HomeSectionItemTvp]", t =>
        {
            t.Columns.Add("SortOrder", typeof(int));
            t.Columns.Add("ItemType", typeof(string));
            t.Columns.Add("Title", typeof(string));
            t.Columns.Add("Subtitle", typeof(string));
            t.Columns.Add("Body", typeof(string));
            t.Columns.Add("ImageUrl", typeof(string));
            t.Columns.Add("ImageAlt", typeof(string));
            t.Columns.Add("LinkUrl", typeof(string));
            t.Columns.Add("CtaText", typeof(string));
            t.Columns.Add("IconKey", typeof(string));
            t.Columns.Add("Colour", typeof(string));
            t.Columns.Add("Variant", typeof(string));
            t.Columns.Add("IsActive", typeof(bool));
        }, v.Items.Select(i => new object?[]
        {
            i.SortOrder, i.ItemType, i.Title, i.Subtitle, i.Body, i.ImageUrl, i.ImageAlt, i.LinkUrl, i.CtaText, i.IconKey, i.Colour, i.Variant, i.IsActive,
        }));

        return await sp.ExecuteScalarAsync<int>("[content].[usp_HomeSection_Save]", new
        {
            v.Id,
            v.Page,
            v.Type,
            v.Name,
            v.Eyebrow,
            v.Title,
            v.Subtitle,
            v.Body,
            v.LinkUrl,
            v.LinkText,
            v.Placement,
            v.SourceRule,
            v.SortOrder,
            v.IsActive,
            v.StartsAt,
            v.EndsAt,
            Items = items,
            v.RowVer,
            UserId = userId,
        }, cancellationToken);
    }

    public Task DeleteSectionAsync(int id, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[content].[usp_HomeSection_Delete]", new { Id = id }, cancellationToken);

    public Task ReorderSectionsAsync(string page, IReadOnlyList<int> sectionIds, long userId, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[content].[usp_HomeSection_Reorder]",
            new { Page = page, SectionIds = Tvp.IdList(sectionIds), UserId = userId }, cancellationToken);

    // ---------------------------------------------------------------- Pages

    public Task<IReadOnlyList<CmsPageRecord>> ListPagesAsync(bool publishedOnly, string? pageGroup, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<CmsPageRecord>("[content].[usp_Page_List]", new { PublishedOnly = publishedOnly, PageGroup = pageGroup }, cancellationToken);

    public Task<CmsPageRecord?> GetPageAsync(int? id, string? slug, bool publishedOnly, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<CmsPageRecord>("[content].[usp_Page_Get]",
            new { Id = id, Slug = slug, PublishedOnly = publishedOnly }, cancellationToken);

    public async Task<int> SavePageAsync(CmsPageWrite v, long userId, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[content].[usp_Page_Save]", new
        {
            v.Id,
            v.Slug,
            v.Title,
            v.MetaDescription,
            v.Body,
            v.PageGroup,
            v.SortOrder,
            v.IsPublished,
            v.RowVer,
            UserId = userId,
        }, cancellationToken);

    public Task DeletePageAsync(int id, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[content].[usp_Page_Delete]", new { Id = id }, cancellationToken);

    // ---------------------------------------------------------------- Settings

    public Task<IReadOnlyList<PlatformSettingRecord>> ListSettingsAsync(bool publicOnly, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<PlatformSettingRecord>("[content].[usp_Setting_List]", new { PublicOnly = publicOnly }, cancellationToken);

    public async Task<PlatformSettingRecord> UpdateSettingAsync(string key, string value, byte[]? rowVer, long userId,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<PlatformSettingRecord>("[content].[usp_Setting_Update]",
            new { Key = key, Value = value, RowVer = rowVer, UserId = userId }, cancellationToken))!;
}
