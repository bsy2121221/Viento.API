using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Common;
using Viento.Models.Ordering;
using Viento.Models.Promotions;
using Viento.Services.Commerce;

namespace Viento.API.Controllers.V1.Sellers;

/// <summary>The approved seller's part of their orders (read-only in Phase 4; accept/pack/ship arrive in Phase 5).</summary>
[Route(ApiRoutes.V1 + "/seller/orders")]
[Authorize(Policy = Policies.ApprovedSeller)]
public sealed class SellerOrdersController(ICurrentUser currentUser, IOrderService orders) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<SellerOrderListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] OrderListQuery query, CancellationToken cancellationToken) =>
        FromResult(await orders.ListForSellerAsync(currentUser.RequiredUserId, query, cancellationToken));

    /// <summary>Order or sub-order number. Shows only this seller's items and amounts.</summary>
    [HttpGet("{orderNumber}")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(string orderNumber, CancellationToken cancellationToken) =>
        FromResult(await orders.GetForSellerAsync(currentUser.RequiredUserId, orderNumber, cancellationToken));
}

/// <summary>Seller-funded coupons: they apply only to this seller's products, and the seller pays the discount.</summary>
[Route(ApiRoutes.V1 + "/seller/coupons")]
[Authorize(Policy = Policies.ApprovedSeller)]
public sealed class SellerCouponsController(ICurrentUser currentUser, ICouponService coupons) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<CouponResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] CouponListQuery query, CancellationToken cancellationToken) =>
        FromResult(await coupons.ListForSellerAsync(currentUser.RequiredUserId, query, cancellationToken));

    [HttpGet("{id:int}")]
    [ProducesResponseType<CouponResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken) =>
        FromResult(await coupons.GetForSellerAsync(currentUser.RequiredUserId, id, cancellationToken));

    [HttpPost]
    [ProducesResponseType<CouponResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] SaveCouponRequest request, CancellationToken cancellationToken) =>
        CreatedFromResult(await coupons.CreateForSellerAsync(currentUser.RequiredUserId, request, cancellationToken), nameof(Get), c => new { id = c.Id });

    [HttpPut("{id:int}")]
    [ProducesResponseType<CouponResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(int id, [FromBody] SaveCouponRequest request, CancellationToken cancellationToken) =>
        FromResult(await coupons.UpdateForSellerAsync(currentUser.RequiredUserId, id, request, cancellationToken));
}
