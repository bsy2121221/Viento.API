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
internal sealed class OrderPlacedHandler(ISmsSender sms, IEmailSender email, ILogger<OrderPlacedHandler> logger) : IOutboxMessageHandler
{
    public string MessageType => OrderEvents.OrderPlaced;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var e = OrderEvents.Read(message) ?? throw new InvalidOperationException("Empty order placed payload.");
        var total = PricingEngine.Rupees(e.GrandTotal);
        var payment = e.PaymentMethod == PaymentMethod.Cod ? $"Pay {total} on delivery." : $"Payment of {total} received.";

        // Buyer
        await sms.SendAsync(new SmsMessage(e.BuyerMobileE164,
            $"VIENTO: Your order {e.OrderNumber} ({e.ItemCount} item{(e.ItemCount == 1 ? "" : "s")}) is placed. {payment} Track it in My Orders."),
            cancellationToken);

        if (!string.IsNullOrWhiteSpace(e.BuyerEmail))
        {
            var rows = new StringBuilder();
            foreach (var i in e.Items)
                rows.Append($"<tr><td>{H(i.Name)}{(i.VariantText is null ? "" : $" ({H(i.VariantText)})")}</td><td>{i.Qty}</td><td>{PricingEngine.Rupees(i.LineTotal)}</td></tr>");
            var html = $"<p>Hello {H(e.BuyerName)},</p><p>Thank you for shopping with VIENTO. Your order <strong>{e.OrderNumber}</strong> has been placed.</p>" +
                       $"<table cellpadding=\"4\"><tr><th align=\"left\">Item</th><th>Qty</th><th>Amount</th></tr>{rows}</table>" +
                       $"<p>Total: <strong>{total}</strong>. {H(payment)}</p><p>Delivering to: {H(e.ShipTo)}</p><p>Team VIENTO</p>";
            var text = $"Hello {e.BuyerName},\n\nYour order {e.OrderNumber} has been placed.\n" +
                       string.Join("\n", e.Items.Select(i => $"- {i.Name} x {i.Qty}: {PricingEngine.Rupees(i.LineTotal)}")) +
                       $"\n\nTotal: {total}. {payment}\nDelivering to: {e.ShipTo}\n\nTeam VIENTO";
            await email.SendAsync(new EmailMessage(e.BuyerEmail, $"Order {e.OrderNumber} placed", html, text), cancellationToken);
        }

        // Each seller
        foreach (var s in e.Sellers)
        {
            if (string.IsNullOrWhiteSpace(s.OwnerMobileE164))
            {
                logger.LogWarning("No mobile for seller {SellerId}; new order alert for {SubOrder} not sent.", s.SellerId, s.SubOrderNumber);
                continue;
            }

            var cod = e.PaymentMethod == PaymentMethod.Cod ? " (cash on delivery)" : string.Empty;
            await sms.SendAsync(new SmsMessage(s.OwnerMobileE164,
                $"VIENTO Seller: New order {s.SubOrderNumber} - {s.ItemCount} item{(s.ItemCount == 1 ? "" : "s")}, {PricingEngine.Rupees(s.Total)}{cod}. Please accept it in your seller panel."),
                cancellationToken);

            if (!string.IsNullOrWhiteSpace(s.Email))
            {
                var list = string.Join("", s.Items.Select(i => $"<li>{H(i.Name)}{(i.VariantText is null ? "" : $" ({H(i.VariantText)})")} x {i.Qty}</li>"));
                await email.SendAsync(new EmailMessage(s.Email, $"New order {s.SubOrderNumber}",
                    $"<p>You have a new order for {H(s.StoreName ?? "your store")}.</p><ul>{list}</ul><p>Order value: {PricingEngine.Rupees(s.Total)}{cod}.</p>" +
                    "<p>Please accept and pack it from your seller panel.</p><p>Team VIENTO</p>",
                    $"New order {s.SubOrderNumber}: " + string.Join(", ", s.Items.Select(i => $"{i.Name} x {i.Qty}")) +
                    $". Order value {PricingEngine.Rupees(s.Total)}{cod}."), cancellationToken);
            }
        }
    }

    private static string H(string value) => WebUtility.HtmlEncode(value);
}
