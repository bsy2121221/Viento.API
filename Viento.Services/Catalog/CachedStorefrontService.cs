using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Viento.Models.Catalog;
using Viento.Models.Common;

namespace Viento.Services.Catalog;

/// <summary>
/// Phase 8 (performance): a small, bounded in-memory cache for the anonymous storefront reads (search/listing,
/// product page, shops, brands). Entries live <see cref="CatalogOptions.PublicCacheSeconds"/> seconds (default 30), so a
/// change by a seller or an admin shows up within that time. Only successful results are cached.
/// Not cached on purpose: variant price/stock look-ups (cart) and categories (they have their own cache).
/// Set Catalog:PublicCacheSeconds to 0 to switch the cache off.
/// </summary>
internal sealed class PublicCatalogCache : IDisposable
{
    public PublicCatalogCache(IOptions<CatalogOptions> options)
    {
        var o = options.Value;
        Ttl = TimeSpan.FromSeconds(Math.Max(0, o.PublicCacheSeconds));
        // Own cache with a size limit: search keys come from the query string, so the number of entries must be capped.
        Cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = Math.Max(100, o.PublicCacheMaxEntries) });
    }

    public MemoryCache Cache { get; }
    public TimeSpan Ttl { get; }
    public bool Enabled => Ttl > TimeSpan.Zero;

    public void Dispose() => Cache.Dispose();
}

internal sealed class CachedStorefrontService(StorefrontService inner, PublicCatalogCache cache) : IStorefrontService
{
    public Task<IReadOnlyList<CategoryResponse>> GetCategoriesAsync(CancellationToken cancellationToken = default) =>
        inner.GetCategoriesAsync(cancellationToken);

    public Task<Result<IReadOnlyList<CategoryAttributeResponse>>> GetCategoryAttributesAsync(int categoryId, CancellationToken cancellationToken = default) =>
        inner.GetCategoryAttributesAsync(categoryId, cancellationToken);

    public async Task<IReadOnlyList<BrandResponse>> GetBrandsAsync(string? search, CancellationToken cancellationToken = default) =>
        (await GetOrAddAsync("brands:" + (search?.Trim().ToLowerInvariant() ?? string.Empty),
            async () => Result.Success(await inner.GetBrandsAsync(search, cancellationToken)))).Value;

    public Task<Result<ProductSearchResponse>> SearchAsync(ProductSearchQuery query, CancellationToken cancellationToken = default) =>
        GetOrAddAsync("search:" + JsonSerializer.Serialize(query), () => inner.SearchAsync(query, cancellationToken));

    public Task<Result<ProductDetailResponse>> GetProductAsync(string slug, CancellationToken cancellationToken = default) =>
        GetOrAddAsync("product:" + (slug?.Trim().ToLowerInvariant() ?? string.Empty), () => inner.GetProductAsync(slug!, cancellationToken));

    public Task<IReadOnlyList<VariantLookupResponse>> GetVariantsAsync(IReadOnlyList<long> variantIds, CancellationToken cancellationToken = default) =>
        inner.GetVariantsAsync(variantIds, cancellationToken); // cart: always live

    public async Task<IReadOnlyList<PublicSellerResponse>> GetSellersAsync(int top, CancellationToken cancellationToken = default) =>
        (await GetOrAddAsync("sellers:" + top, async () => Result.Success(await inner.GetSellersAsync(top, cancellationToken)))).Value;

    public Task<Result<PublicSellerResponse>> GetSellerAsync(string slug, CancellationToken cancellationToken = default) =>
        GetOrAddAsync("seller:" + (slug?.Trim().ToLowerInvariant() ?? string.Empty), () => inner.GetSellerAsync(slug!, cancellationToken));

    private async Task<Result<T>> GetOrAddAsync<T>(string key, Func<Task<Result<T>>> load)
    {
        if (!cache.Enabled) return await load();
        if (key.Length > 1000) return await load(); // odd, very long query strings are not worth caching

        if (cache.Cache.TryGetValue(key, out T? hit) && hit is not null) return Result.Success(hit);

        var result = await load();
        if (result.IsSuccess && result.Value is not null)
            cache.Cache.Set(key, result.Value, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = cache.Ttl, Size = 1 });
        return result;
    }
}
