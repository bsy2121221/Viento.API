using System.Data;
using Dapper;
using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.Models.Catalog;
using Viento.Models.Common;

namespace Viento.DataAccess.Repositories.Catalog;

internal sealed class CatalogMasterRepository(IStoredProcedureExecutor sp) : ICatalogMasterRepository
{
    public Task<IReadOnlyList<CategoryRecord>> ListCategoriesAsync(bool includeInactive, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<CategoryRecord>("[catalog].[usp_Category_List]", new { IncludeInactive = includeInactive }, cancellationToken);

    public async Task<int> SaveCategoryAsync(CategoryWrite v, long userId, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[catalog].[usp_Category_Save]", new
        {
            v.Id,
            v.ParentId,
            v.Name,
            v.Slug,
            v.Description,
            v.IconKey,
            v.ImageUrl,
            v.Colour,
            v.SortOrder,
            v.IsActive,
            v.CommissionPercent,
            v.DefaultHsnCode,
            v.DefaultGstRate,
            RowVer = v.RowVer,
            UserId = userId,
        }, cancellationToken);

    public Task<CategoryAttributesData> GetCategoryAttributesAsync(int categoryId, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[catalog].[usp_Category_GetAttributes]", new { CategoryId = categoryId }, async grid =>
            new CategoryAttributesData(
                (await grid.ReadAsync<CategoryAttributeRecord>()).AsList(),
                (await grid.ReadAsync<AttributeValueRecord>()).AsList()), cancellationToken);

    public Task SetCategoryAttributesAsync(int categoryId, IReadOnlyList<int> attributeIds, IReadOnlyList<int> requiredIds, long userId,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[catalog].[usp_CategoryAttribute_Set]", new
        {
            CategoryId = categoryId,
            AttributeIds = Tvp.IdList(attributeIds),
            RequiredIds = Tvp.IdList(requiredIds),
            UserId = userId,
        }, cancellationToken);

    public Task<IReadOnlyList<BrandRecord>> ListBrandsAsync(bool includeInactive, string? search, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<BrandRecord>("[catalog].[usp_Brand_List]", new { IncludeInactive = includeInactive, Search = search }, cancellationToken);

    public async Task<int> SaveBrandAsync(BrandWrite v, long userId, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[catalog].[usp_Brand_Save]",
            new { v.Id, v.Name, v.Slug, v.LogoUrl, v.IsActive, RowVer = v.RowVer, UserId = userId }, cancellationToken);

    public Task<AttributeListData> ListAttributesAsync(bool includeInactive, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[catalog].[usp_Attribute_List]", new { IncludeInactive = includeInactive }, async grid =>
            new AttributeListData(
                (await grid.ReadAsync<AttributeRecord>()).AsList(),
                (await grid.ReadAsync<AttributeValueRecord>()).AsList()), cancellationToken);

    public async Task<int> SaveAttributeAsync(AttributeWrite v, long userId, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[catalog].[usp_Attribute_Save]", new
        {
            v.Id,
            v.Code,
            v.Name,
            InputType = (byte)v.InputType,
            v.IsVariantAxis,
            v.IsFilterable,
            v.SortOrder,
            v.IsActive,
            RowVer = v.RowVer,
            UserId = userId,
        }, cancellationToken);

    public async Task<int> SaveAttributeValueAsync(AttributeValueWrite v, long userId, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[catalog].[usp_AttributeValue_Save]",
            new { v.Id, v.AttributeId, v.Value, v.Slug, v.ColourHex, v.SortOrder, v.IsActive, UserId = userId }, cancellationToken);
}

internal sealed class ProductRepository(IStoredProcedureExecutor sp) : IProductRepository
{
    public Task<ProductSaveData> SaveAsync(long sellerId, ProductWrite v, long userId, CancellationToken cancellationToken = default)
    {
        var variants = Tvp.Create("[catalog].[VariantTvp]", t =>
        {
            t.Columns.Add("RowKey", typeof(int));
            t.Columns.Add("Id", typeof(long));
            t.Columns.Add("Sku", typeof(string));
            t.Columns.Add("Mrp", typeof(decimal));
            t.Columns.Add("SellingPrice", typeof(decimal));
            t.Columns.Add("WeightGrams", typeof(int));
            t.Columns.Add("LengthCm", typeof(decimal));
            t.Columns.Add("BreadthCm", typeof(decimal));
            t.Columns.Add("HeightCm", typeof(decimal));
            t.Columns.Add("IsActive", typeof(bool));
        }, v.Variants.Select(x => new object?[]
        {
            x.RowKey, x.Id, x.Sku, x.Mrp, x.SellingPrice, x.WeightGrams, x.LengthCm, x.BreadthCm, x.HeightCm, x.IsActive,
        }));

        var variantValues = Tvp.Create("[catalog].[VariantValueTvp]", t =>
        {
            t.Columns.Add("RowKey", typeof(int));
            t.Columns.Add("AttributeValueId", typeof(int));
        }, v.Variants.SelectMany(x => x.OptionValueIds.Distinct().Select(id => new object?[] { x.RowKey, id })));

        var specs = TextPairs(v.Specs.Select(s => (s.Label, (string?)s.Value)));
        var highlights = TextPairs(v.Highlights.Select(h => (h, (string?)null)));

        return sp.QueryMultipleAsync("[catalog].[usp_Product_Save]", new
        {
            SellerId = sellerId,
            v.ProductId,
            RowVer = v.RowVer,
            v.CategoryId,
            v.BrandId,
            v.Name,
            v.Slug,
            v.ShortDescription,
            v.Description,
            v.HsnCode,
            v.GstRate,
            v.ReturnPolicyDays,
            v.IsCodAllowed,
            v.ImageNote,
            Variants = variants,
            VariantValues = variantValues,
            Specs = specs,
            Highlights = highlights,
            AttributeValueIds = Tvp.IdList(v.AttributeValueIds),
            v.AutoApprove,
            UserId = userId,
        }, async grid => new ProductSaveData(
            await grid.ReadSingleAsync<ProductSaveResult>(),
            (await grid.ReadAsync<VariantKeyRecord>()).AsList()), cancellationToken);
    }

    private static SqlMapper.ICustomQueryParameter TextPairs(IEnumerable<(string Label, string? Value)> rows) =>
        Tvp.Create("[catalog].[TextPairTvp]", t =>
        {
            t.Columns.Add("Ordinal", typeof(int));
            t.Columns.Add("Label", typeof(string));
            t.Columns.Add("Value", typeof(string));
        }, rows.Select((r, i) => new object?[] { i, r.Label, r.Value }));

    public Task<ProductData?> GetAsync(long? productId, string? slug, long? sellerId, bool publicOnly, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[catalog].[usp_Product_Get]",
            new { ProductId = productId, Slug = slug, SellerId = sellerId, PublicOnly = publicOnly }, async grid =>
            {
                var product = await grid.ReadSingleOrDefaultAsync<ProductRecord>();
                var variants = (await grid.ReadAsync<VariantRecord>()).AsList();
                var values = (await grid.ReadAsync<VariantValueRecord>()).AsList();
                var images = (await grid.ReadAsync<ProductImageRecord>()).AsList();
                var specs = (await grid.ReadAsync<ProductSpecRecord>()).AsList();
                var highlights = (await grid.ReadAsync<ProductHighlightRecord>()).AsList();
                var attributes = (await grid.ReadAsync<ProductAttributeValueRecord>()).AsList();
                var history = (await grid.ReadAsync<ProductHistoryRecord>()).AsList();
                return product is null ? null : new ProductData(product, variants, values, images, specs, highlights, attributes, history);
            }, cancellationToken);

    public Task<PagedResult<ProductListRecord>> ListAsync(long? sellerId, ProductStatus? status, int? categoryId, string? search, bool lowStock,
        PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<ProductListRecord>("[catalog].[usp_Product_List]", new
        {
            SellerId = sellerId,
            Status = (byte?)status,
            CategoryId = categoryId,
            Search = search,
            LowStock = lowStock,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, paging, cancellationToken);

    public Task<IReadOnlyList<ProductStatusCount>> GetStatusCountsAsync(long? sellerId, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<ProductStatusCount>("[catalog].[usp_Product_StatusCounts]", new { SellerId = sellerId }, cancellationToken);

    public async Task<ProductStatus> SubmitAsync(long sellerId, long productId, bool autoApprove, long userId, CancellationToken cancellationToken = default)
    {
        var row = await sp.QuerySingleOrDefaultAsync<ProductStatusCount>("[catalog].[usp_Product_Submit]",
            new { SellerId = sellerId, ProductId = productId, AutoApprove = autoApprove, UserId = userId }, cancellationToken);
        return row!.Status;
    }

    public async Task<ProductStatusChangeRecord> ChangeStatusAsync(long productId, long? sellerId, ProductStatus toStatus, string? reason,
        byte[]? rowVersion, long byUserId, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<ProductStatusChangeRecord>("[catalog].[usp_Product_ChangeStatus]", new
        {
            ProductId = productId,
            SellerId = sellerId,
            ToStatus = (byte)toStatus,
            Reason = reason,
            RowVer = rowVersion,
            ByUserId = byUserId,
        }, cancellationToken))!;

    public Task DeleteAsync(long sellerId, long productId, long userId, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[catalog].[usp_Product_Delete]", new { SellerId = sellerId, ProductId = productId, UserId = userId }, cancellationToken);

    public Task SetFeaturedAsync(long productId, bool isFeatured, long userId, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[catalog].[usp_Product_SetFeatured]", new { ProductId = productId, IsFeatured = isFeatured, UserId = userId }, cancellationToken);

    public Task UpdatePricesAsync(long sellerId, IReadOnlyList<VariantPriceWrite> prices, long userId, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[catalog].[usp_Variant_UpdatePrices]", new
        {
            SellerId = sellerId,
            Prices = Tvp.Create("[catalog].[VariantPriceTvp]", t =>
            {
                t.Columns.Add("VariantId", typeof(long));
                t.Columns.Add("Mrp", typeof(decimal));
                t.Columns.Add("SellingPrice", typeof(decimal));
            }, prices.Select(p => new object?[] { p.VariantId, p.Mrp, p.SellingPrice })),
            UserId = userId,
        }, cancellationToken);

    public async Task<ProductImageRecord> AddImageAsync(long sellerId, long productId, ProductImageWrite image, bool autoApprove, long userId,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<ProductImageRecord>("[catalog].[usp_ProductImage_Add]", new
        {
            SellerId = sellerId,
            ProductId = productId,
            image.FileKey,
            image.Url,
            image.AltText,
            image.AttributeValueId,
            image.SizeBytes,
            AutoApprove = autoApprove,
            UserId = userId,
        }, cancellationToken))!;

    public Task<string?> DeleteImageAsync(long sellerId, long productId, long imageId, long userId, CancellationToken cancellationToken = default) =>
        sp.ExecuteScalarAsync<string?>("[catalog].[usp_ProductImage_Delete]",
            new { SellerId = sellerId, ProductId = productId, ImageId = imageId, UserId = userId }, cancellationToken);

    public Task ReorderImagesAsync(long sellerId, long productId, IReadOnlyList<long> imageIds, long userId, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[catalog].[usp_ProductImage_Reorder]",
            new { SellerId = sellerId, ProductId = productId, ImageIds = Tvp.IdList(imageIds), UserId = userId }, cancellationToken);

    public Task<ProductSearchData> SearchAsync(ProductSearchCriteria c, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[catalog].[usp_Product_Search]", new
        {
            c.Search,
            c.CategoryId,
            c.SellerId,
            BrandIds = Tvp.IdList(c.BrandIds),
            AttributeValueIds = Tvp.IdList(c.AttributeValueIds),
            c.MinPrice,
            c.MaxPrice,
            c.MinDiscount,
            c.MinRating,
            c.InStockOnly,
            c.FeaturedOnly,
            c.PageNumber,
            c.PageSize,
            c.SortBy,
        }, async grid => new ProductSearchData(
            (await grid.ReadAsync<ProductCardRecord>()).AsList(),
            await grid.ReadSingleOrDefaultAsync<int>(),
            (await grid.ReadAsync<CategoryFacetRecord>()).AsList(),
            (await grid.ReadAsync<BrandFacetRecord>()).AsList(),
            (await grid.ReadAsync<AttributeFacetRecord>()).AsList(),
            await grid.ReadSingleOrDefaultAsync<PriceRangeRecord>()), cancellationToken);

    public Task<IReadOnlyList<VariantLookupRecord>> GetVariantsAsync(IReadOnlyList<long> variantIds, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<VariantLookupRecord>("[catalog].[usp_Variant_GetMany]", new { VariantIds = Tvp.IdList(variantIds) }, cancellationToken);

    public Task<IReadOnlyList<ProductCardRecord>> GetCardsAsync(IReadOnlyList<long> productIds, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<ProductCardRecord>("[catalog].[usp_Product_GetCards]", new { ProductIds = Tvp.IdList(productIds) }, cancellationToken);
}

internal sealed class InventoryRepository(IStoredProcedureExecutor sp) : IInventoryRepository
{
    public Task SetStockAsync(long sellerId, IReadOnlyList<StockLevelWrite> items, StockChangeReason reason, string? note, bool allowCreate, long userId,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[inventory].[usp_Stock_Set]", new
        {
            SellerId = sellerId,
            Items = Tvp.Create("[inventory].[StockSetTvp]", t =>
            {
                t.Columns.Add("VariantId", typeof(long));
                t.Columns.Add("OnHand", typeof(int));
                t.Columns.Add("LowStockThreshold", typeof(int));
            }, items.Select(i => new object?[] { i.VariantId, i.OnHand, i.LowStockThreshold })),
            Reason = (byte)reason,
            Note = note,
            AllowCreate = allowCreate,
            ByUserId = userId,
        }, cancellationToken);

    public Task<PagedResult<StockListRecord>> ListAsync(long? sellerId, string? search, string? filter, PagedRequest paging,
        CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<StockListRecord>("[inventory].[usp_Stock_List]", new
        {
            SellerId = sellerId,
            Search = search,
            StockFilter = filter,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, paging, cancellationToken);

    public async Task<StockSummaryRecord> GetSummaryAsync(long? sellerId, CancellationToken cancellationToken = default) =>
        await sp.QuerySingleOrDefaultAsync<StockSummaryRecord>("[inventory].[usp_Stock_Summary]", new { SellerId = sellerId }, cancellationToken)
        ?? new StockSummaryRecord();

    public Task ReserveAsync(Guid checkoutSessionId, IReadOnlyList<VariantQty> items, DateTime expiresAt, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[inventory].[usp_Stock_Reserve]",
            new { CheckoutSessionId = checkoutSessionId, Items = Tvp.StockQty(items), ExpiresAt = expiresAt }, cancellationToken);

    public Task ReleaseAsync(Guid checkoutSessionId, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[inventory].[usp_Reservation_Release]", new { CheckoutSessionId = checkoutSessionId }, cancellationToken);

    public async Task<int> ExtendAsync(Guid checkoutSessionId, DateTime expiresAt, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[inventory].[usp_Reservation_Extend]",
            new { CheckoutSessionId = checkoutSessionId, ExpiresAt = expiresAt }, cancellationToken);

    public Task CommitAsync(Guid checkoutSessionId, IReadOnlyList<VariantQty> items, long orderId, long byUserId,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[inventory].[usp_Reservation_Commit]", new
        {
            CheckoutSessionId = checkoutSessionId,
            Items = Tvp.StockQty(items),
            OrderId = orderId,
            ByUserId = byUserId,
        }, cancellationToken);

    public async Task<int> ExpireStaleAsync(int batchSize, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[inventory].[usp_Reservation_ExpireStale]", new { BatchSize = batchSize }, cancellationToken);

    public Task RestockAsync(IReadOnlyList<VariantQty> items, StockChangeReason reason, string refType, long refId, string? note, long? byUserId,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[inventory].[usp_Stock_Restock]", new
        {
            Items = Tvp.StockQty(items),
            Reason = (byte)reason,
            RefType = refType,
            RefId = refId,
            Note = note is { Length: > 200 } ? note[..200] : note,
            ByUserId = byUserId,
        }, cancellationToken);

    public Task DeductAsync(IReadOnlyList<VariantQty> items, string refType, long refId, string? note, long? byUserId,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[inventory].[usp_Stock_Deduct]", new
        {
            Items = Tvp.StockQty(items),
            RefType = refType,
            RefId = refId,
            Note = note is { Length: > 200 } ? note[..200] : note,
            ByUserId = byUserId,
        }, cancellationToken);
}

internal sealed class PublicSellerRepository(IStoredProcedureExecutor sp) : IPublicSellerRepository
{
    public Task<(PublicSellerRecord Seller, IReadOnlyList<SellerCategoryRecord> Categories)?> GetBySlugAsync(string slug,
        CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync<(PublicSellerRecord, IReadOnlyList<SellerCategoryRecord>)?>("[sellers].[usp_Seller_GetPublic]", new { Slug = slug },
            async grid =>
            {
                var seller = await grid.ReadSingleOrDefaultAsync<PublicSellerRecord>();
                var categories = (await grid.ReadAsync<SellerCategoryRecord>()).AsList();
                return seller is null ? null : (seller, categories);
            }, cancellationToken);

    public Task<IReadOnlyList<PublicSellerRecord>> ListAsync(int top, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<PublicSellerRecord>("[sellers].[usp_Seller_ListPublic]", new { Top = top }, cancellationToken);

    public Task<Viento.Models.Fulfilment.SellerShippingProfile?> GetShippingProfileAsync(long sellerId, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[sellers].[usp_Seller_GetShippingProfile]", new { SellerId = sellerId }, async grid =>
        {
            var seller = await grid.ReadSingleOrDefaultAsync<Viento.Models.Fulfilment.SellerShippingProfileRecord>();
            var addresses = (await grid.ReadAsync<Viento.Models.Fulfilment.SellerProfileAddressRecord>()).AsList();
            return seller is null ? null : new Viento.Models.Fulfilment.SellerShippingProfile(seller, addresses);
        }, cancellationToken);

    public Task<IReadOnlyList<Viento.Models.Sellers.SellerContactRecord>> GetContactsAsync(IReadOnlyList<long> sellerIds,
        CancellationToken cancellationToken = default) =>
        sp.QueryAsync<Viento.Models.Sellers.SellerContactRecord>("[sellers].[usp_Seller_GetContacts]",
            new { SellerIds = Tvp.IdList(sellerIds) }, cancellationToken);
}
