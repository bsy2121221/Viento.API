using Viento.Services.Notifications;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Viento.DataAccess.IRepositories;
using Viento.Models.Ordering;
using Viento.Models.Outbox;
using Viento.Models.Sellers;
using Viento.Services.Infrastructure.Messaging;
using Viento.Services.Infrastructure.Outbox;

namespace Viento.Services.Commerce;

/// <summary>Outbox payload for "Ordering.OrderPlaced". Carries everything the notifications need (no lookups in the handler).</summary>
public sealed record OrderPlacedEvent(
    long OrderId,
    string OrderNumber,
    DateTime PlacedAt,
    PaymentMethod PaymentMethod,
    decimal GrandTotal,
    int ItemCount,
    string BuyerName,
    string BuyerMobileE164,
    string? BuyerEmail,
    string ShipTo,
    IReadOnlyList<OrderPlacedItem> Items,
    IReadOnlyList<OrderPlacedSeller> Sellers);

public sealed record OrderPlacedItem(string Name, string? VariantText, int Qty, decimal LineTotal);

public sealed record OrderPlacedSeller(
    long SellerId,
    string SubOrderNumber,
    string? StoreName,
    string? OwnerMobileE164,
    string? Email,
    int ItemCount,
    decimal Total,
    IReadOnlyList<OrderPlacedItem> Items);

internal static class OrderEvents
{
    public const string OrderPlaced = "Ordering.OrderPlaced";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Call inside the order placement unit of work, so the message exists only if the order commits.</summary>
    public static Task EnqueueOrderPlacedAsync(this IOutboxRepository outbox, OrderPlacedEvent e, CancellationToken cancellationToken) =>
        outbox.EnqueueAsync(OrderPlaced, JsonSerializer.Serialize(e, Json), cancellationToken);

    public static OrderPlacedEvent? Read(OutboxMessage message) => JsonSerializer.Deserialize<OrderPlacedEvent>(message.Payload, Json);

    public static OrderPlacedEvent Build(OrderPlaceResult order, IReadOnlyList<PlacedSellerOrder> sellerOrders, PricingResult pricing,
        PaymentMethod method, decimal codFee, string buyerName, string buyerMobile, string? buyerEmail, AddressSnapshot address,
        IReadOnlyList<SellerContactRecord> contacts)
    {
        static OrderPlacedItem Item(PricedLine l) => new(l.ProductName, l.VariantText, l.Qty, l.LineTotal);

        return new OrderPlacedEvent(
            order.OrderId,
            order.OrderNumber,
            order.PlacedAt,
            method,
            pricing.GrandTotal + codFee,
            pricing.ItemCount,
            buyerName,
            buyerMobile,
            buyerEmail,
            $"{address.ContactName}, {address.City} {address.Pincode}",
            pricing.Lines.Select(Item).ToList(),
            sellerOrders.Select(so =>
            {
                var contact = contacts.FirstOrDefault(c => c.SellerId == so.SellerId);
                return new OrderPlacedSeller(
                    so.SellerId,
                    so.SubOrderNumber,
                    contact?.StoreName,
                    contact?.OwnerMobileE164,
                    contact?.Email,
                    so.ItemCount,
                    so.Total,
                    pricing.Lines.Where(l => l.SellerId == so.SellerId).Select(Item).ToList());
            }).ToList());
    }
}

/// <summary>
/// "Ordering.OrderPlaced": SMS (and email when there is one) to the buyer, and a new-order alert to each seller.
/// Runs from the outbox dispatcher; the dev senders write the messages to the API console log.
/// </summary>
/// <summary>
/// "Ordering.OrderPlaced": the order confirmation to the buyer (order.placed) and a new-order alert to each seller
/// (seller.order.new), through the notification templates. Runs from the outbox dispatcher.
/// </summary>
internal sealed class OrderPlacedHandler(INotificationDispatcher dispatcher, ILogger<OrderPlacedHandler> logger) : IOutboxMessageHandler
{
    public string MessageType => OrderEvents.OrderPlaced;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var e = OrderEvents.Read(message) ?? throw new InvalidOperationException("Empty order placed payload.");
        var total = PricingEngine.Rupees(e.GrandTotal);
        var payment = e.PaymentMethod == PaymentMethod.Cod ? $"Pay {total} on delivery." : $"Payment of {total} received.";
        var key = message.MessageId.ToString("N");

        static string Line(OrderPlacedItem i) =>
            $"- {i.Name}{(i.VariantText is null ? "" : $" ({i.VariantText})")} x {i.Qty}: {PricingEngine.Rupees(i.LineTotal)}";

        // Buyer (the user is found by mobile for the in-app bell)
        await dispatcher.DispatchAsync(new NotificationRequest(TemplateCodes.OrderPlaced,
            new NotificationRecipient(null, e.BuyerMobileE164, e.BuyerEmail, FirstName(e.BuyerName)),
            new Dictionary<string, string?>
            {
                ["orderNumber"] = e.OrderNumber,
                ["itemsText"] = $"{e.ItemCount} item{(e.ItemCount == 1 ? "" : "s")}",
                ["total"] = total,
                ["paymentText"] = payment,
                ["itemsList"] = string.Join("\n", e.Items.Select(Line)),
                ["shipTo"] = e.ShipTo,
            }, $"/orders/{e.OrderNumber}"), $"{key}:buyer", cancellationToken);

        // Each seller
        foreach (var s in e.Sellers)
        {
            if (string.IsNullOrWhiteSpace(s.OwnerMobileE164) && string.IsNullOrWhiteSpace(s.Email))
            {
                logger.LogWarning("No contact for seller {SellerId}; new order alert for {SubOrder} not sent.", s.SellerId, s.SubOrderNumber);
                continue;
            }

            await dispatcher.DispatchAsync(new NotificationRequest(TemplateCodes.SellerNewOrder,
                new NotificationRecipient(null, s.OwnerMobileE164, s.Email, null),
                new Dictionary<string, string?>
                {
                    ["subOrderNumber"] = s.SubOrderNumber,
                    ["storeName"] = s.StoreName ?? "your store",
                    ["itemsText"] = $"{s.ItemCount} item{(s.ItemCount == 1 ? "" : "s")}",
                    ["total"] = PricingEngine.Rupees(s.Total),
                    ["codText"] = e.PaymentMethod == PaymentMethod.Cod ? "(cash on delivery)" : string.Empty,
                    ["itemsList"] = string.Join("\n", s.Items.Select(i => $"- {i.Name}{(i.VariantText is null ? "" : $" ({i.VariantText})")} x {i.Qty}")),
                }, $"/seller/orders/{s.SubOrderNumber}"), $"{key}:s{s.SellerId}", cancellationToken);
        }
    }

    private static string? FirstName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
}
