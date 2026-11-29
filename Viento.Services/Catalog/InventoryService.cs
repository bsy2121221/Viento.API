using Microsoft.Extensions.Logging;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Models.Sellers;

namespace Viento.Services.Catalog;

/// <summary>Stock and quick price updates (seller) and the stock overview (admin).</summary>
public interface IInventoryService
{
    Task<Result<PagedResult<StockItemResponse>>> ListForSellerAsync(long userId, StockListQuery query, CancellationToken cancellationToken = default);
    Task<Result<StockSummaryResponse>> GetSellerSummaryAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>Bulk update: absolute stock levels, alert levels and prices in one transaction.</summary>
    Task<Result<StockSummaryResponse>> UpdateAsync(long userId, InventoryUpdateRequest request, CancellationToken cancellationToken = default);

    Task<PagedResult<StockItemResponse>> ListAllAsync(StockListQuery query, CancellationToken cancellationToken = default);
    Task<StockSummaryResponse> GetSummaryAsync(CancellationToken cancellationToken = default);
}

internal sealed class InventoryService(
    ISellerRepository sellers,
    IInventoryRepository inventory,
    IProductRepository products,
    IUnitOfWork unitOfWork,
    ILogger<InventoryService> logger) : IInventoryService
{
    private static readonly Error NotApproved =
        Error.Forbidden("Catalog.SellerNotApproved", "Your seller account must be approved before you can manage stock.");

    public async Task<Result<PagedResult<StockItemResponse>>> ListForSellerAsync(long userId, StockListQuery query, CancellationToken cancellationToken = default)
    {
        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;
        return await ListAsync(seller.Id, query, includeSeller: false, cancellationToken);
    }

    public async Task<Result<StockSummaryResponse>> GetSellerSummaryAsync(long userId, CancellationToken cancellationToken = default)
    {
        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;
        return ToSummary(await inventory.GetSummaryAsync(seller.Id, cancellationToken));
    }

    public async Task<Result<StockSummaryResponse>> UpdateAsync(long userId, InventoryUpdateRequest request, CancellationToken cancellationToken = default)
    {
        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;

        if (request.Reason is not (StockChangeReason.Restock or StockChangeReason.Adjustment))
            return Error.Validation("Inventory.InvalidReason", "Choose restock or adjustment.");
        if (request.Items.Select(i => i.VariantId).Distinct().Count() != request.Items.Length)
            return Error.Validation("Inventory.DuplicateVariant", "Each variant can appear only once.");
        if (request.Items.Any(i => (i.Mrp is null) != (i.SellingPrice is null)))
            return Error.Validation("Catalog.InvalidPrice", "Send both the MRP and the selling price to change a price.");
        if (request.Items.Any(i => i.SellingPrice > i.Mrp))
            return Error.Validation("Catalog.InvalidPrice", "The selling price cannot be higher than the MRP.");
        if (request.Items.Any(i => i.LowStockThreshold is not null && i.OnHand is null))
            return Error.Validation("Inventory.OnHandRequired", "Send the stock quantity together with the low-stock alert level.");

        var prices = request.Items.Where(i => i.Mrp is not null)
            .Select(i => new VariantPriceWrite(i.VariantId, decimal.Round(i.Mrp!.Value, 2), decimal.Round(i.SellingPrice!.Value, 2))).ToList();
        var stock = request.Items.Where(i => i.OnHand is not null)
            .Select(i => new StockLevelWrite(i.VariantId, i.OnHand!.Value, i.LowStockThreshold)).ToList();
        if (prices.Count == 0 && stock.Count == 0) return Error.Validation("Inventory.NothingToUpdate", "There is nothing to update.");

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            if (prices.Count > 0) await products.UpdatePricesAsync(seller.Id, prices, userId, cancellationToken);
            if (stock.Count > 0)
                await inventory.SetStockAsync(seller.Id, stock, request.Reason, request.Note?.Trim(), allowCreate: false, userId, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        logger.LogInformation("Seller {SellerCode} updated {Stock} stock levels and {Prices} prices.", seller.SellerCode, stock.Count, prices.Count);
        return ToSummary(await inventory.GetSummaryAsync(seller.Id, cancellationToken));
    }

    public Task<PagedResult<StockItemResponse>> ListAllAsync(StockListQuery query, CancellationToken cancellationToken = default) =>
        ListAsync(query.SellerId, query, includeSeller: true, cancellationToken);

    public async Task<StockSummaryResponse> GetSummaryAsync(CancellationToken cancellationToken = default) =>
        ToSummary(await inventory.GetSummaryAsync(null, cancellationToken));

    private async Task<PagedResult<StockItemResponse>> ListAsync(long? sellerId, StockListQuery query, bool includeSeller, CancellationToken cancellationToken)
    {
        var filter = query.Filter?.Trim().ToLowerInvariant() is "low" or "out" ? query.Filter.Trim().ToLowerInvariant() : null;
        var page = await inventory.ListAsync(sellerId, query.Search, filter, query, cancellationToken);
        return new PagedResult<StockItemResponse>(page.Items.Select(s => CatalogMapper.ToStockItem(s, includeSeller)).ToList(), page.TotalCount,
            page.PageNumber, page.PageSize);
    }

    private static StockSummaryResponse ToSummary(StockSummaryRecord s) => new()
    {
        VariantCount = s.VariantCount,
        LowStockCount = s.LowStockCount,
        OutOfStockCount = s.OutOfStockCount,
        UnitsAvailable = s.UnitsAvailable,
    };

    private async Task<SellerSummaryRecord?> SellerAsync(long userId, CancellationToken cancellationToken)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        return seller?.Status == SellerStatus.Approved ? seller : null;
    }
}
