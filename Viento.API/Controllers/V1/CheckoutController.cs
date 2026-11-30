using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Ordering;
using Viento.Services.Commerce;

namespace Viento.API.Controllers.V1;

/// <summary>
/// Checkout (signed-in customers): 1) POST checkout/sessions with an address id → priced summary, stock held for 15 minutes;
/// 2) POST checkout/sessions/{id}/pay with cod or online. COD places the order at once. Online returns the gateway
/// details; the order is placed when the payment is confirmed (poll GET payments/{intentId}/status).
/// </summary>
[Route(ApiRoutes.V1)]
[Authorize(Policy = Policies.Customer)]
public sealed class CheckoutController(ICurrentUser currentUser, ICheckoutService checkout) : ApiControllerBase
{
    /// <summary>Prices the cart for the address, checks delivery and COD, and reserves the stock.</summary>
    [HttpPost("checkout/sessions")]
    [EnableRateLimiting(RateLimitPolicies.Checkout)]
    [ProducesResponseType<CheckoutSessionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Create([FromBody] CreateCheckoutRequest request, CancellationToken cancellationToken) =>
        FromResult(await checkout.CreateSessionAsync(currentUser.RequiredUserId, request, cancellationToken));

    [HttpGet("checkout/sessions/{sessionId:guid}")]
    [ProducesResponseType<CheckoutSessionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid sessionId, CancellationToken cancellationToken) =>
        FromResult(await checkout.GetSessionAsync(currentUser.RequiredUserId, sessionId, cancellationToken));

    /// <summary>Pays for the session. Body: { "method": "cod" } or { "method": "online" }. Safe to call again.</summary>
    [HttpPost("checkout/sessions/{sessionId:guid}/pay")]
    [EnableRateLimiting(RateLimitPolicies.Checkout)]
    [ProducesResponseType<PayResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Pay(Guid sessionId, [FromBody] PayRequest request, CancellationToken cancellationToken) =>
        FromResult(await checkout.PayAsync(currentUser.RequiredUserId, sessionId, request, cancellationToken));

    /// <summary>Whether VIENTO delivers to a PIN code, and whether cash on delivery is available there.</summary>
    [HttpGet("pincodes/{pincode}/serviceability")]
    [AllowAnonymous]
    [ProducesResponseType<ServiceabilityResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Serviceability(string pincode, CancellationToken cancellationToken) =>
        FromResult(await checkout.CheckPincodeAsync(pincode, cancellationToken));
}
