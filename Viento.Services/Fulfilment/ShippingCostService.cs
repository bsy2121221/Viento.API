using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Finance;
using Viento.Models.Finance;
using Viento.Models.Fulfilment;
using Viento.Models.Ordering;
using Viento.Services.Finance;

namespace Viento.Services.Fulfilment;

/// <summary>
/// What VIENTO pays the courier, per seller order (each seller's parcel ships on its own, from that seller's pickup
/// address), so that the charges can be passed to that seller's ledger:
/// <list type="bullet">
/// <item>Estimated forward cost: quoted right after the order is placed (seller pickup PIN -> buyer PIN, item weight,
/// COD flag); a background sweep retries parcels whose quote failed.</item>
/// <item>Actual forward cost: the rate of the courier the AWB was booked with (packed weight).</item>
/// <item>RTO cost: the courier's RTO rate, else <see cref="MarketplaceSettings.RtoChargePercentOfForward"/> of the forward cost.</item>
/// <item>Return pickup: quoted with is_return = 1 (buyer PIN -> seller return PIN) and split by the marketplace shares
/// (buyer share off the refund, seller share to the seller ledger).</item>
/// </list>
/// Every method is best effort: a failed quote is logged and never blocks the order, the shipment or the return.
/// </summary>
internal interface IShippingCostService
{
    /// <summary>Quotes the forward rate of seller orders without an estimate (orderId: only that order's parcels).</summary>
    Task<int> EstimatePendingAsync(long? orderId, CancellationToken cancellationToken = default);

    Task RecordBookedAsync(SellerOrderDetailRecord so, ShipmentBooking booking, BookedShipment booked, CancellationToken cancellationToken = default);

    Task RecordRtoAsync(SellerOrderDetailRecord so, CancellationToken cancellationToken = default);

    Task<ReturnShippingCostRecord?> RecordReturnPickupAsync(ReturnRecord r, ShipmentBooking booking, BookedShipment? booked,
        CancellationToken cancellationToken = default);
}

internal sealed class ShippingCostService(
    IShippingCostRepository costs,
    IShippingProvider provider,
    IPublicSellerRepository sellers,
    IMarketplaceSettingsService marketplace,
    IOptions<ShippingCostOptions> options,
    ILogger<ShippingCostService> logger) : IShippingCostService
{
    private readonly ShippingCostOptions _o = options.Value;

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public async Task<int> EstimatePendingAsync(long? orderId, CancellationToken cancellationToken = default)
    {
        if (!provider.IsAvailable) return 0;
        var pending = await costs.ListForEstimateAsync(orderId, Math.Clamp(_o.SweepBatchSize, 1, 500), Math.Max(1, _o.MaxEstimateAttempts),
            Math.Max(1, _o.EstimateMaxAgeDays), cancellationToken);
        var done = 0;

        // Each seller order on its own: its seller's pickup PIN code, its own weight and its own COD flag.
        foreach (var so in pending)
        {
            try
            {
                var pickup = (await sellers.GetShippingProfileAsync(so.SellerId, cancellationToken))?.Pickup;
                if (pickup is null)
                {
                    logger.LogWarning("Shipping estimate for {SubOrder}: the seller has no pickup address.", so.SubOrderNumber);
                    await costs.SetSellerOrderCostAsync(so.Id, failedAttempt: true, cancellationToken: cancellationToken);
                    continue;
                }

                var quote = await provider.QuoteAsync(new ShippingRateRequest(pickup.Pincode, so.DeliveryPincode, Math.Max(1, so.WeightGrams),
                    so.PaymentMethod == (byte)PaymentMethod.Cod, so.DeclaredValue, IsReturn: false), cancellationToken);
                if (quote is null)
                {
                    logger.LogWarning("Shipping estimate for {SubOrder}: no courier from {From} to {To}.", so.SubOrderNumber, pickup.Pincode, so.DeliveryPincode);
                    await costs.SetSellerOrderCostAsync(so.Id, failedAttempt: true, cancellationToken: cancellationToken);
                    continue;
                }

                await costs.SetSellerOrderCostAsync(so.Id, estimatedCost: Round(quote.Rate), courierName: quote.CourierName,
                    cancellationToken: cancellationToken);
                done++;
                logger.LogInformation("Shipping estimate for {SubOrder}: {Rate} ({Courier}, {Weight} g, {From} -> {To}).", so.SubOrderNumber, quote.Rate,
                    quote.CourierName, so.WeightGrams, pickup.Pincode, so.DeliveryPincode);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Shipping estimate for {SubOrder} failed; it will be retried.", so.SubOrderNumber);
                await TryAsync(() => costs.SetSellerOrderCostAsync(so.Id, failedAttempt: true, cancellationToken: CancellationToken.None));
            }
        }
        return done;
    }

    public async Task RecordBookedAsync(SellerOrderDetailRecord so, ShipmentBooking booking, BookedShipment booked,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var quote = await provider.QuoteAsync(new ShippingRateRequest(booking.From.Pincode, booking.To.Pincode, booking.WeightGrams, booking.IsCod,
                booking.DeclaredValue, IsReturn: false, booked.CourierCompanyId, booked.CourierName), cancellationToken);
            if (quote is null)
            {
                logger.LogWarning("Actual shipping cost for {SubOrder}: no rate returned; the estimate ({Estimate}) will be used.", so.SubOrderNumber,
                    so.EstimatedForwardShippingCost);
                return;
            }
            await costs.SetSellerOrderCostAsync(so.Id, actualCost: Round(quote.Rate), courierName: booked.CourierName, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Actual shipping cost for {SubOrder} could not be recorded; the estimate will be used.", so.SubOrderNumber);
        }
    }

    public async Task RecordRtoAsync(SellerOrderDetailRecord so, CancellationToken cancellationToken = default)
    {
        if (so.RtoShippingCost is not null) return;
        try
        {
            var forward = so.ActualForwardShippingCost ?? so.EstimatedForwardShippingCost;
            if (forward is null) return; // self-shipped or never quoted: VIENTO paid no courier
            var market = await marketplace.GetAsync(cancellationToken);
            var rto = Round(forward.Value * market.RtoChargePercentOfForward / 100m);
            await costs.SetSellerOrderCostAsync(so.Id, rtoCost: rto, cancellationToken: cancellationToken);
            logger.LogInformation("RTO charge for {SubOrder}: {Rto} ({Percent}% of forward {Forward}).", so.SubOrderNumber, rto,
                market.RtoChargePercentOfForward, forward);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "RTO charge for {SubOrder} could not be recorded.", so.SubOrderNumber);
        }
    }

    public async Task<ReturnShippingCostRecord?> RecordReturnPickupAsync(ReturnRecord r, ShipmentBooking booking, BookedShipment? booked,
        CancellationToken cancellationToken = default)
    {
        if (r.Type != ReturnType.Return) return null;
        try
        {
            // Reverse pickup: from the buyer to this seller's return address.
            var quote = await provider.QuoteAsync(new ShippingRateRequest(booking.To.Pincode, booking.From.Pincode, booking.WeightGrams, false,
                booking.DeclaredValue, IsReturn: true, booked?.CourierCompanyId, booked?.CourierName), cancellationToken);
            if (quote is null)
            {
                logger.LogWarning("Return {ReturnNumber}: no reverse pickup rate; no return shipping is deducted.", r.ReturnNumber);
                return null;
            }

            var market = await marketplace.GetAsync(cancellationToken);
            var reverse = Round(quote.Rate);
            var buyer = Math.Min(r.RefundAmount, Round(reverse * market.CustomerReturnShippingSharePercent / 100m));
            var seller = Round(reverse * market.SellerReturnShippingSharePercent / 100m);
            var saved = await costs.SetReturnCostAsync(r.Id, reverse, buyer, seller, cancellationToken);
            logger.LogInformation("Return {ReturnNumber}: reverse pickup {Reverse}, buyer pays {Buyer} ({BuyerPct}%), seller pays {Seller} ({SellerPct}%).",
                r.ReturnNumber, reverse, buyer, market.CustomerReturnShippingSharePercent, seller, market.SellerReturnShippingSharePercent);
            return saved;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Return {ReturnNumber}: the reverse pickup charge could not be recorded.", r.ReturnNumber);
            return null;
        }
    }

    private async Task TryAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Ignored failure while recording a failed shipping estimate.");
        }
    }
}
