using System.Text.Json;
using Microsoft.Extensions.Logging;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.DataAccess.IRepositories.Identity;
using Viento.DataAccess.IRepositories.People;
using Viento.Models.Ordering;
using Viento.Models.Payments;

namespace Viento.Services.Commerce;

internal static class CommerceJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T Deserialize<T>(string json) where T : new() => JsonSerializer.Deserialize<T>(json, Options) ?? new T();
}

/// <summary>
/// Places the order for a checkout session. One unit of work across modules (each procedure writes only its own schema):
/// ordering.usp_Order_Place → inventory.usp_Reservation_Commit → promotions.usp_CouponUsage_Record →
/// cart.usp_Cart_RemoveOrdered → outbox "Ordering.OrderPlaced" → payments.usp_PaymentIntent_Complete (online).
/// Idempotent: usp_Order_Place returns the existing order for a session that already has one, and then nothing else is
/// written again. Used by COD checkout, the payment webhook, the payment status check and the reconciliation job.
/// </summary>
internal interface IOrderPlacer
{
    Task<OrderPlaceResult> PlaceAsync(CheckoutSessionRecord session, PaymentMethod method, PaymentIntentRecord? intent,
        CancellationToken cancellationToken = default);
}

internal sealed class OrderPlacer(
    IOrderRepository orders,
    IInventoryRepository inventory,
    ICouponRepository coupons,
    ICartRepository carts,
    IPaymentRepository payments,
    IOutboxRepository outbox,
    IUserRepository users,
    IPersonRepository persons,
    IPublicSellerRepository sellers,
    IUnitOfWork unitOfWork,
    ILogger<OrderPlacer> logger) : IOrderPlacer
{
    public async Task<OrderPlaceResult> PlaceAsync(CheckoutSessionRecord session, PaymentMethod method, PaymentIntentRecord? intent,
        CancellationToken cancellationToken = default)
    {
        var pricing = CommerceJson.Deserialize<PricingResult>(session.PricingSnapshot);
        var address = CommerceJson.Deserialize<AddressSnapshot>(session.ShippingAddress);
        var online = method == PaymentMethod.Online;

        // Reads first (outside the transaction): buyer contact and seller contacts for the notifications.
        var auth = await users.GetAuthByIdAsync(session.UserId, cancellationToken);
        var person = auth?.User.PersonId is { } personId ? await persons.GetByIdAsync(personId, cancellationToken) : null;
        var buyerName = person?.FullName ?? address.ContactName;
        var buyerEmail = person?.Email ?? auth?.User.Email;
        var buyerMobile = auth?.User.MobileE164 ?? address.ContactMobile;
        var sellerContacts = await sellers.GetContactsAsync(pricing.Sellers.Select(s => s.SellerId).ToList(), cancellationToken);

        var items = pricing.Lines.Select(l => new VariantQty(l.VariantId, l.Qty)).ToList();
        var codFee = online ? 0m : session.CodFee;

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var placed = await orders.PlaceAsync(new OrderPlaceWrite(
                session.SessionId,
                session.UserId,
                method,
                online ? PaymentStatus.Paid : PaymentStatus.Pending,
                codFee,
                pricing.Coupon is { IsApplied: true } ? pricing.Coupon.Code : null,
                buyerName,
                buyerMobile,
                buyerEmail,
                address,
                pricing,
                AllowClosedSession: online), session.UserId, cancellationToken);

            var order = placed.Order;
            if (order.IsNew)
            {
                await inventory.CommitAsync(session.SessionId, items, order.OrderId, session.UserId, cancellationToken);

                if (pricing.Coupon is { IsApplied: true, CouponId: { } couponId })
                    await coupons.RecordUsageAsync(couponId, session.UserId, order.OrderId, pricing.Coupon.Discount, enforceLimits: !online,
                        cancellationToken);

                await carts.RemoveOrderedAsync(session.UserId, items, cancellationToken);

                await outbox.EnqueueOrderPlacedAsync(OrderEvents.Build(order, placed.SellerOrders, pricing, method, codFee, buyerName,
                    buyerMobile, buyerEmail, address, sellerContacts), cancellationToken);
            }

            if (intent is not null)
                await payments.CompleteAsync(intent.Id, PaymentIntentStatus.Paid, order.OrderId, null, cancellationToken);

            await unitOfWork.CommitAsync(cancellationToken);

            if (order.IsNew)
                logger.LogInformation("Order {OrderNumber} placed ({Method}, {Total}) for session {SessionId}.", order.OrderNumber, method,
                    pricing.GrandTotal + codFee, session.SessionId);
            return order;
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
