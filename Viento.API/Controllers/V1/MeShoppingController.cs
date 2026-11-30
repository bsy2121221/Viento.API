using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Models.Ordering;
using Viento.Services.Commerce;

namespace Viento.API.Controllers.V1;

/// <summary>The signed-in customer's orders, wishlist and recently viewed products.</summary>
[Route(ApiRoutes.V1 + "/me")]
[Authorize(Policy = Policies.Customer)]
public sealed class MeShoppingController(ICurrentUser currentUser, IOrderService orders, ICartService cart) : ApiControllerBase
{
    /// <summary>My orders, newest first.</summary>
    [HttpGet("orders")]
    [ProducesResponseType<PagedResult<OrderListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Orders([FromQuery] OrderListQuery query, CancellationToken cancellationToken) =>
        Ok(await orders.ListMineAsync(currentUser.RequiredUserId, query, cancellationToken));

    [HttpGet("orders/{orderNumber}")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Order(string orderNumber, CancellationToken cancellationToken) =>
        FromResult(await orders.GetMineAsync(currentUser.RequiredUserId, orderNumber, cancellationToken));

    /// <summary>Wishlist products (live ones only), newest first.</summary>
    [HttpGet("wishlist")]
    [ProducesResponseType<IReadOnlyList<ProductCardResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Wishlist(CancellationToken cancellationToken) =>
        Ok(await cart.GetWishlistAsync(currentUser.RequiredUserId, cancellationToken));

    /// <summary>Ids of the wishlist products (for the heart buttons).</summary>
    [HttpGet("wishlist/ids")]
    [ProducesResponseType<IReadOnlyList<long>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> WishlistIds(CancellationToken cancellationToken) =>
        Ok(await cart.GetWishlistIdsAsync(currentUser.RequiredUserId, cancellationToken));

    /// <summary>Adds a product. Returns the wishlist ids.</summary>
    [HttpPut("wishlist/{productId:long}")]
    [ProducesResponseType<IReadOnlyList<long>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AddToWishlist(long productId, CancellationToken cancellationToken) =>
        FromResult(await cart.AddToWishlistAsync(currentUser.RequiredUserId, productId, cancellationToken));

    /// <summary>Removes a product. Returns the wishlist ids.</summary>
    [HttpDelete("wishlist/{productId:long}")]
    [ProducesResponseType<IReadOnlyList<long>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RemoveFromWishlist(long productId, CancellationToken cancellationToken) =>
        Ok(await cart.RemoveFromWishlistAsync(currentUser.RequiredUserId, productId, cancellationToken));

    [HttpGet("recently-viewed")]
    [ProducesResponseType<IReadOnlyList<ProductCardResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RecentlyViewed([FromQuery] int top = 12, CancellationToken cancellationToken = default) =>
        Ok(await cart.GetRecentlyViewedAsync(currentUser.RequiredUserId, top, cancellationToken));

    /// <summary>Records a product page view.</summary>
    [HttpPost("recently-viewed/{productId:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> AddRecentlyViewed(long productId, CancellationToken cancellationToken) =>
        FromResult(await cart.AddRecentlyViewedAsync(currentUser.RequiredUserId, productId, cancellationToken));
}
