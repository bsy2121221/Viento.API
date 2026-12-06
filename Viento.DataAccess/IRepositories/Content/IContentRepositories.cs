using Viento.Models.Content;

namespace Viento.DataAccess.IRepositories.Content;

/// <summary>content schema: banners, home sections, CMS pages and platform settings.</summary>
public interface IContentRepository
{
    /// <param name="activeAt">Storefront: now (UTC), only live banners. Admin: null, every banner.</param>
    Task<IReadOnlyList<BannerRecord>> ListBannersAsync(string? placement, DateTime? activeAt, CancellationToken cancellationToken = default);

    Task<BannerRecord?> GetBannerAsync(int id, CancellationToken cancellationToken = default);

    Task<int> SaveBannerAsync(BannerWrite values, long userId, CancellationToken cancellationToken = default);

    Task DeleteBannerAsync(int id, CancellationToken cancellationToken = default);

    /// <param name="activeAt">Storefront: now (UTC), only live sections and active items. Admin: null, everything.</param>
    Task<HomeSectionsData> ListSectionsAsync(string page, DateTime? activeAt, CancellationToken cancellationToken = default);

    Task<(HomeSectionRecord Section, IReadOnlyList<HomeSectionItemRecord> Items)?> GetSectionAsync(int id, CancellationToken cancellationToken = default);

    Task<int> SaveSectionAsync(HomeSectionWrite values, long userId, CancellationToken cancellationToken = default);

    Task DeleteSectionAsync(int id, CancellationToken cancellationToken = default);

    Task ReorderSectionsAsync(string page, IReadOnlyList<int> sectionIds, long userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CmsPageRecord>> ListPagesAsync(bool publishedOnly, string? pageGroup, CancellationToken cancellationToken = default);

    Task<CmsPageRecord?> GetPageAsync(int? id, string? slug, bool publishedOnly, CancellationToken cancellationToken = default);

    Task<int> SavePageAsync(CmsPageWrite values, long userId, CancellationToken cancellationToken = default);

    Task DeletePageAsync(int id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PlatformSettingRecord>> ListSettingsAsync(bool publicOnly, CancellationToken cancellationToken = default);

    Task<PlatformSettingRecord> UpdateSettingAsync(string key, string value, byte[]? rowVer, long userId, CancellationToken cancellationToken = default);
}
