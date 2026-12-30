using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.DataAccess.IRepositories.People;
using Viento.Models.Cart;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Models.Ordering;
using Viento.Models.Payments;
using Viento.Services.People;
using Viento.Services.Finance;

namespace Viento.Services.Commerce;

/// <summary>
/// Checkout: address → priced summary (stock reserved) → payment.
/// 1. POST checkout/sessions prices the cart for the chosen address (serviceability, coupon, delivery, COD), reserves
///    the stock for <see cref="CheckoutOptions.ReservationMinutes"/> and stores the snapshot.
/// 2. POST checkout/sessions/{id}/pay: COD places the order at once; online creates the gateway order and returns what the
///    browser needs to open the payment window. The order is then placed by the verified webhook (or the status check).
/// </summary>
public interface ICheckoutService
{
    Task<Result<CheckoutSessionResponse>> CreateSessionAsync(long userId, CreateCheckoutRequest request, CancellationToken cancellationToken = default);
    Task<Result<CheckoutSessionResponse>> GetSessionAsync(long userId, Guid sessionId, CancellationToken cancellationToken = default);
    Task<Result<PayResponse>> PayAsync(long userId, Guid sessionId, PayRequest request, CancellationToken cancellationToken = default);
    Task<Result<ServiceabilityResponse>> CheckPincodeAsync(string pincode, CancellationToken cancellationToken = default);
}

internal sealed class CheckoutService(
    ICartReader cartReader,
    ICouponLoader couponLoader,
    IProfileService profiles,
    IPersonAddressRepository addresses,
    IMasterDataRepository masters,
    IOrderRepository orders,
    IInventoryRepository inventory,
    IPaymentRepository payments,
    IPaymentGateway gateway,
    IOrderPlacer placer,
    IUnitOfWork unitOfWork,
    IOptions<CheckoutOptions> checkoutOptions,
    IMarketplaceSettingsService marketplace,
    IOptions<PaymentOptions> paymentOptions,
    IClock clock,
    ILogger<CheckoutService> logger) : ICheckoutService
{
    private readonly CheckoutOptions _options = checkoutOptions.Value;
    private readonly PaymentOptions _payments = paymentOptions.Value;

    private static readonly Error SessionNotFound =
        Error.NotFound("Ordering.SessionNotFound", "This checkout was not found. Please start again from your cart.");
    private static readonly Error SessionExpired =
        Error.Conflict("Ordering.SessionExpired", "This checkout has expired. Please review your cart and try again.");

    public async Task<Result<CheckoutSessionResponse>> CreateSessionAsync(long userId, CreateCheckoutRequest request,
        CancellationToken cancellationToken = default)
    {
        // Cart: fixed for stock changes first; any change must be seen by the buyer before paying.
        var cart = await cartReader.LoadAsync(new CartOwner(userId, null), cancellationToken);
        if (cart.Notices.Count > 0)
            return Error.Conflict("Ordering.CartChanged", "Your cart was updated: " + string.Join(" ", cart.Notices) + " Please review it and continue.");
        if (cart.Lines.Count == 0) return Error.Validation("Ordering.EmptyCart", "Your cart is empty.");

        // Address from the buyer's address book.
        var personId = await profiles.EnsurePersonIdAsync(userId, cancellationToken);
        if (personId.IsFailure) return personId.Error;
        var address = await addresses.GetAsync(personId.Value, request.AddressId, cancellationToken);
        if (address is null) return Error.NotFound("Ordering.AddressNotFound", "Choose one of your saved addresses.");

        var pin = await masters.GetPincodeAsync(address.Pincode, cancellationToken);
        var serviceable = Serviceability(address.Pincode, pin);
        if (!serviceable.IsServiceable) return Error.Validation("Ordering.NotServiceable", serviceable.Message!);

        var code = cart.Data.Cart?.CouponCode;
        var coupon = code is null ? null : await couponLoader.LoadAsync(code, userId, cancellationToken);
        var pricing = PricingEngine.Price(cart.Lines, coupon, code, new PricingDestination(address.Pincode, pin), _options,
            await marketplace.GetAsync(cancellationToken), clock.UtcNow);

        var snapshot = new AddressSnapshot
        {
            PersonAddressId = address.Id,
            ContactName = address.ContactName,
            ContactMobile = address.ContactMobile,
            Line1 = address.Line1,
            Line2 = address.Line2,
            Landmark = address.Landmark,
            City = address.City,
            StateName = address.StateName,
            StateCode = address.StateCode,
            Pincode = address.Pincode,
        };

        var sessionId = Guid.NewGuid();
        var expiresAt = clock.UtcNow.AddMinutes(_options.ReservationMinutes);
        var applied = pricing.Coupon is { IsApplied: true } ? pricing.Coupon : null;

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var cancelled = await orders.CreateSessionAsync(new CheckoutSessionWrite(
                sessionId,
                userId,
                address.Id,
                CommerceJson.Serialize(snapshot),
                applied?.CouponId,
                applied?.Code,
                CommerceJson.Serialize(pricing),
                pricing,
                expiresAt), cancellationToken);

            foreach (var old in cancelled) await inventory.ReleaseAsync(old, cancellationToken);

            await inventory.ReserveAsync(sessionId, pricing.Lines.Select(l => new VariantQty(l.VariantId, l.Qty)).ToList(), expiresAt, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        var session = await orders.GetSessionAsync(sessionId, userId, cancellationToken);
        return ToResponse(session!);
    }

    public async Task<Result<CheckoutSessionResponse>> GetSessionAsync(long userId, Guid sessionId, CancellationToken cancellationToken = default)
    {
        var session = await orders.GetSessionAsync(sessionId, userId, cancellationToken);
        return session is null ? SessionNotFound : ToResponse(session);
    }

    public async Task<Result<PayResponse>> PayAsync(long userId, Guid sessionId, PayRequest request, CancellationToken cancellationToken = default)
    {
        var session = await orders.GetSessionAsync(sessionId, userId, cancellationToken);
        if (session is null) return SessionNotFound;
        if (session.OrderNumber is not null) return new PayResponse { Status = "placed", OrderNumber = session.OrderNumber };
        if (session.Status is CheckoutSessionStatus.Expired or CheckoutSessionStatus.Cancelled || session.ExpiresAt <= clock.UtcNow)
            return SessionExpired;

        if (request.Method == PaymentMethod.Cod)
        {
            if (!session.IsCodAvailable)
                return Error.Validation("Ordering.CodNotAvailable", session.CodUnavailableReason ?? "Cash on delivery is not available for this order.");
            if (session.Status == CheckoutSessionStatus.PaymentPending)
                return Error.Conflict("Ordering.PaymentInProgress",
                    "An online payment was started for this checkout. Complete it, or go back to your cart to start again with cash on delivery.");

            var order = await placer.PlaceAsync(session, PaymentMethod.Cod, null, cancellationToken);
            return new PayResponse { Status = "placed", OrderNumber = order.OrderNumber };
        }

        if (request.Method != PaymentMethod.Online) return Error.Validation("Ordering.InvalidPaymentMethod", "Choose cash on delivery or pay online.");

        // Online: keep the session and its stock for the payment window, then create (or reuse) the gateway order.
        var holdUntil = clock.UtcNow.AddMinutes(_options.PaymentWindowMinutes);
        await orders.StartPaymentAsync(sessionId, userId, holdUntil, cancellationToken);
        if (await inventory.ExtendAsync(sessionId, holdUntil, cancellationToken) == 0)
        {
            var pricing = CommerceJson.Deserialize<PricingResult>(session.PricingSnapshot);
            await inventory.ReserveAsync(sessionId, pricing.Lines.Select(l => new VariantQty(l.VariantId, l.Qty)).ToList(), holdUntil, cancellationToken);
        }

        var intent = await payments.CreateIntentAsync(Guid.NewGuid(), sessionId, userId, gateway.Name, session.GrandTotal, cancellationToken);
        if (intent.Status == PaymentIntentStatus.Paid && intent.OrderId is not null)
            return new PayResponse { Status = "placed", OrderNumber = (await orders.GetSessionAsync(sessionId, userId, cancellationToken))?.OrderNumber };
        if (intent.Status != PaymentIntentStatus.Created)
            return Error.Conflict("Payments.IntentClosed", "This payment can no longer be completed. Please go back to your cart and try again.");
        if (!string.Equals(intent.Gateway, gateway.Name, StringComparison.OrdinalIgnoreCase))
            return Error.Conflict("Payments.GatewayChanged", "The payment setup changed. Please go back to your cart and try again.");

        var gatewayOrderId = intent.GatewayOrderId;
        if (gatewayOrderId is null)
        {
            gatewayOrderId = await gateway.CreateOrderAsync(ToPaise(intent.Amount), intent.CurrencyCode, sessionId.ToString("N")[..20],
                new Dictionary<string, string> { ["checkoutSessionId"] = sessionId.ToString(), ["intentId"] = intent.IntentId.ToString() },
                cancellationToken);
            gatewayOrderId = await payments.SetGatewayOrderAsync(intent.Id, gatewayOrderId, cancellationToken) ?? gatewayOrderId;
            logger.LogInformation("Payment {IntentId}: {Gateway} order {GatewayOrderId} for {Amount}.", intent.IntentId, gateway.Name, gatewayOrderId,
                intent.Amount);
        }

        var profile = await profiles.GetAsync(userId, cancellationToken);
        var address = CommerceJson.Deserialize<AddressSnapshot>(session.ShippingAddress);
        return new PayResponse
        {
            Status = "paymentRequired",
            Payment = new GatewayCheckoutResponse
            {
                IntentId = intent.IntentId,
                Gateway = gateway.Name,
                KeyId = gateway.PublicKeyId,
                GatewayOrderId = gatewayOrderId,
                AmountPaise = ToPaise(intent.Amount),
                Amount = intent.Amount,
                Currency = intent.CurrencyCode,
                BusinessName = _payments.BusinessName,
                Description = $"{session.ItemCount} item{(session.ItemCount == 1 ? "" : "s")}",
                PrefillName = profile.IsSuccess && profile.Value.FirstName is not null
                    ? $"{profile.Value.FirstName} {profile.Value.LastName}".Trim()
                    : address.ContactName,
                PrefillEmail = profile.IsSuccess ? profile.Value.Email : null,
                PrefillContact = profile.IsSuccess ? profile.Value.Mobile : null,
            },
        };
    }

    public async Task<Result<ServiceabilityResponse>> CheckPincodeAsync(string pincode, CancellationToken cancellationToken = default)
    {
        var pin = pincode?.Trim() ?? string.Empty;
        if (pin.Length != 6 || !pin.All(char.IsAsciiDigit) || pin[0] == '0')
            return Error.Validation("People.InvalidPincode", "Enter a valid 6-digit PIN code.");
        return Serviceability(pin, await masters.GetPincodeAsync(pin, cancellationToken));
    }

    private ServiceabilityResponse Serviceability(string pincode, Viento.Models.People.PincodeInfo? info)
    {
        var known = info is not null;
        var serviceable = known ? info!.IsServiceable : _options.AllowUnlistedPincodes;
        var cod = serviceable && known && info!.IsCodAvailable && _options.CodEnabled;
        return new ServiceabilityResponse
        {
            Pincode = pincode,
            IsKnownPincode = known,
            IsServiceable = serviceable,
            IsCodAvailable = cod,
            City = info?.City,
            State = info?.StateName,
            DeliveryDaysMin = _options.DeliveryDaysMin,
            DeliveryDaysMax = _options.DeliveryDaysMax,
            Message = !serviceable
                ? $"Sorry, we do not deliver to PIN code {pincode} yet."
                : cod
                    ? $"Delivery in {_options.DeliveryDaysMin}-{_options.DeliveryDaysMax} days. Cash on delivery available."
                    : $"Delivery in {_options.DeliveryDaysMin}-{_options.DeliveryDaysMax} days. Prepaid orders only for this PIN code.",
        };
    }

    internal static long ToPaise(decimal amount) => (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);

    private CheckoutSessionResponse ToResponse(CheckoutSessionRecord s)
    {
        var pricing = CommerceJson.Deserialize<PricingResult>(s.PricingSnapshot);
        var address = CommerceJson.Deserialize<AddressSnapshot>(s.ShippingAddress);
        var expired = s.Status is CheckoutSessionStatus.Open or CheckoutSessionStatus.PaymentPending && s.ExpiresAt <= clock.UtcNow;

        return new CheckoutSessionResponse
        {
            SessionId = s.SessionId,
            Status = expired ? CheckoutSessionStatus.Expired : s.Status,
            ExpiresAt = s.ExpiresAt,
            Address = address,
            Sellers = pricing.Sellers.Select(g => new CheckoutSellerResponse
            {
                Seller = new SellerRefResponse { Id = g.SellerId, Name = g.SellerName, Slug = g.SellerSlug },
                ItemsTotal = g.ItemsTotal,
                Discount = g.Discount,
                Shipping = g.ShippingFee,
                ShippingWaived = g.ShippingWaived,
                CodFee = g.CodFee,
                Total = g.Total,
                Items = pricing.Lines.Where(l => l.SellerId == g.SellerId).Select(l => new CheckoutLineResponse
                {
                    VariantId = l.VariantId,
                    ProductName = l.ProductName,
                    ProductSlug = l.ProductSlug,
                    VariantText = l.VariantText,
                    Sku = l.Sku,
                    ImageUrl = l.ImageUrl,
                    Mrp = l.Mrp,
                    UnitPrice = l.UnitPrice,
                    Quantity = l.Qty,
                    Discount = l.Discount,
                    LineTotal = l.LineTotal,
                    GstRate = l.GstRate,
                    TaxAmount = l.TaxAmount,
                }).ToList(),
            }).ToList(),
            ItemCount = s.ItemCount,
            MrpTotal = pricing.MrpTotal,
            ItemsTotal = s.ItemsTotal,
            Discount = s.DiscountTotal,
            Shipping = s.ShippingTotal,
            ShippingDiscount = pricing.ShippingDiscount,
            Tax = s.TaxTotal,
            Total = s.GrandTotal,
            CodFee = s.CodFee,
            CodTotal = s.GrandTotal + s.CodFee,
            CodFeePerSeller = pricing.CodSellerCount > 0 ? pricing.CodFeePerSeller : s.CodFee,
            CodSellerCount = pricing.CodSellerCount > 0 ? pricing.CodSellerCount : 1,
            IsFreeDelivery = pricing.IsFreeDelivery,
            IsCodAvailable = s.IsCodAvailable,
            CodUnavailableReason = s.CodUnavailableReason,
            Coupon = pricing.Coupon,
            OrderNumber = s.OrderNumber,
            OnlineGateway = gateway.Name,
        };
    }
}
