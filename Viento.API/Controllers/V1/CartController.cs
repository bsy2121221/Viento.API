using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Cart;
using Viento.Models.Promotions;
using Viento.Services.Commerce;

namespace Viento.API.Controllers.V1;

/// <summary>
/// The shopping cart. Signed-in customers use their own cart. Guests: the first add returns a <c>cartToken</c>; send it
/// back in the <c>X-Cart-Token</c> header on every cart call, and call POST cart/merge after signing in.
/// Prices, stock and coupons are re-checked every time the cart is read.
/// </summary>
[Route(ApiRoutes.V1 + "/cart")]
[AllowAnonymous]
public sealed class CartController(ICurrentUser currentUser, ICartService cart, ICouponService coupons) : ApiControllerBase
{
    public const string CartTokenHeader = "X-Cart-Token";

    /// <summary>The cart with live prices, stock, coupon and totals.</summary>
    [HttpGet]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) => Ok(await cart.GetAsync(Owner, cancellationToken));

    /// <summary>Adds a variant (quantities add up). Checks stock and the per-item limit.</summary>
    [HttpPost("items")]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Add([FromBody] AddCartItemRequest request, CancellationToken cancellationToken) =>
        FromResult(await cart.AddAsync(Owner, request, cancellationToken));

    /// <summary>Changes the quantity and/or moves the line to or from "Saved for later".</summary>
    [HttpPut("items/{variantId:long}")]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(long variantId, [FromBody] UpdateCartItemRequest request, CancellationToken cancellationToken) =>
        FromResult(await cart.UpdateAsync(Owner, variantId, request, cancellationToken));

    [HttpDelete("items/{variantId:long}")]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Remove(long variantId, CancellationToken cancellationToken) =>
        Ok(await cart.RemoveAsync(Owner, variantId, cancellationToken));

    /// <summary>Empties the cart (saved-for-later items stay).</summary>
    [HttpDelete]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Clear(CancellationToken cancellationToken) => Ok(await cart.ClearAsync(Owner, cancellationToken));

    /// <summary>Applies a coupon. Fails with the reason when it does not apply to this cart.</summary>
    [HttpPut("coupon")]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ApplyCoupon([FromBody] ApplyCouponRequest request, CancellationToken cancellationToken) =>
        FromResult(await cart.ApplyCouponAsync(Owner, request, cancellationToken));

    [HttpDelete("coupon")]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RemoveCoupon(CancellationToken cancellationToken) => Ok(await cart.RemoveCouponAsync(Owner, cancellationToken));

    /// <summary>Coupons anyone can use ("Available offers").</summary>
    [HttpGet("offers")]
    [ProducesResponseType<IReadOnlyList<PublicCouponResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Offers(CancellationToken cancellationToken) => Ok(await coupons.ListPublicAsync(cancellationToken));

    /// <summary>After sign-in: moves the guest cart (X-Cart-Token header) into the customer's cart. Then forget the token.</summary>
    [HttpPost("merge")]
    [Authorize(Policy = Policies.Customer)]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Merge(CancellationToken cancellationToken) =>
        Ok(await cart.MergeAsync(currentUser.RequiredUserId, GuestToken, cancellationToken));

    /// <summary>Signed-in customers use their own cart; everyone else (guests, and sellers or admins browsing) a guest cart.</summary>
    private CartOwner Owner => currentUser.IsAuthenticated && currentUser.IsInRole(Roles.Customer)
        ? new CartOwner(currentUser.RequiredUserId, null)
        : new CartOwner(null, GuestToken);

    private Guid? GuestToken => Guid.TryParse(Request.Headers[CartTokenHeader].ToString(), out var token) && token != Guid.Empty ? token : null;
}
