using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Common;
using Viento.Models.Ordering;
using Viento.Models.Promotions;
using Viento.Services.Commerce;

namespace Viento.API.Controllers.V1.Admin;

/// <summary>All orders (read-only in Phase 4; fulfilment and refunds arrive in Phase 5). Needs orders.manage.</summary>
[Route(ApiRoutes.V1 + "/admin/orders")]
[Authorize(Policy = Policies.OrdersManage)]
public sealed class AdminOrdersController(IOrderService orders) : ApiControllerBase
{
    /// <summary>Filters: status, paymentStatus, paymentMethod, search (order number, buyer name or mobile), from/to (UTC). sortBy: placedAt, grandTotal, orderNumber.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<OrderListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] OrderListQuery query, CancellationToken cancellationToken) =>
        Ok(await orders.ListAllAsync(query, cancellationToken));

    [HttpGet("{orderNumber}")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(string orderNumber, CancellationToken cancellationToken) =>
        FromResult(await orders.GetAnyAsync(orderNumber, cancellationToken));
}

/// <summary>Coupons, platform or seller funded. Needs promotions.manage (sign in again after running Phase4_Deploy.sql).</summary>
[Route(ApiRoutes.V1 + "/admin/coupons")]
[Authorize(Policy = Policies.PromotionsManage)]
public sealed class AdminCouponsController(ICurrentUser currentUser, ICouponService coupons) : ApiControllerBase
{
    /// <summary>Filters: search (code or title), state (live, scheduled, expired, inactive), sellerId. sortBy: createdAt, code, startsAt, endsAt, usedCount.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<CouponResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] CouponListQuery query, CancellationToken cancellationToken) =>
        FromResult(await coupons.ListAsync(query, cancellationToken));

    [HttpGet("{id:int}")]
    [ProducesResponseType<CouponResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken) => FromResult(await coupons.GetAsync(id, cancellationToken));

    /// <summary>Example: { "code": "DIWALI20", "title": "20% off", "type": "percent", "value": 20, "maxDiscount": 300, "minOrderValue": 999 }</summary>
    [HttpPost]
    [ProducesResponseType<CouponResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] SaveCouponRequest request, CancellationToken cancellationToken) =>
        CreatedFromResult(await coupons.CreateAsync(currentUser.RequiredUserId, request, cancellationToken), nameof(Get), c => new { id = c.Id });

    /// <summary>Replaces the coupon (send rowVersion from the last GET). Set isActive false to switch it off.</summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType<CouponResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(int id, [FromBody] SaveCouponRequest request, CancellationToken cancellationToken) =>
        FromResult(await coupons.UpdateAsync(currentUser.RequiredUserId, id, request, cancellationToken));
}
