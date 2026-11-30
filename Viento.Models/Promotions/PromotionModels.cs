using System.ComponentModel.DataAnnotations;
using Viento.Models.Common;

namespace Viento.Models.Promotions;

/// <summary>Values match promotions.Coupons.Type.</summary>
public enum CouponType : byte
{
    Flat = 1,
    Percent = 2,
    FreeShipping = 3,
}

/// <summary>Values match promotions.Coupons.FundedBy.</summary>
public enum CouponFunding : byte
{
    Platform = 1,
    Seller = 2,
}

// ---------------------------------------------------------------- Records

/// <summary>promotions.usp_Coupon_List / usp_Coupon_Get / usp_Coupon_ListPublic row.</summary>
public sealed class CouponRecord
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? Description { get; init; }
    public CouponType Type { get; init; }
    public decimal Value { get; init; }
    public decimal? MaxDiscount { get; init; }
    public decimal MinOrderValue { get; init; }
    public DateTime StartsAt { get; init; }
    public DateTime? EndsAt { get; init; }
    public int? TotalLimit { get; init; }
    public int? PerUserLimit { get; init; }
    public int UsedCount { get; init; }
    public CouponFunding FundedBy { get; init; }
    public long? SellerId { get; init; }
    public string? SellerName { get; init; }
    public bool IsPublic { get; init; }
    public bool IsActive { get; init; }
    public bool HasScope { get; init; }
    public int UserUsedCount { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
}

/// <summary>A coupon with its scope lists (usp_Coupon_Get).</summary>
public sealed record CouponData(
    CouponRecord Coupon,
    IReadOnlyList<int> CategoryIds,
    IReadOnlyList<long> ProductIds,
    IReadOnlyList<long> SellerIds);

/// <summary>Values written by usp_Coupon_Save.</summary>
public sealed record CouponWrite(
    int? Id,
    string Code,
    string Title,
    string? Description,
    CouponType Type,
    decimal Value,
    decimal? MaxDiscount,
    decimal MinOrderValue,
    DateTime StartsAt,
    DateTime? EndsAt,
    int? TotalLimit,
    int? PerUserLimit,
    CouponFunding FundedBy,
    long? SellerId,
    bool IsPublic,
    bool IsActive,
    IReadOnlyList<int> CategoryIds,
    IReadOnlyList<long> ProductIds,
    IReadOnlyList<long> SellerIds,
    byte[]? RowVer);

// ---------------------------------------------------------------- Requests

/// <summary>Create or update a coupon (admin or seller).</summary>
public sealed class SaveCouponRequest
{
    /// <summary>3 to 30 letters, digits, - or _. Saved in capitals.</summary>
    [Required, StringLength(30, MinimumLength = 3)]
    public string Code { get; init; } = string.Empty;

    [Required, StringLength(100, MinimumLength = 2)]
    public string Title { get; init; } = string.Empty;

    [StringLength(300)]
    public string? Description { get; init; }

    public CouponType Type { get; init; } = CouponType.Flat;

    /// <summary>Rupees off (flat) or percent off (1 to 90). Ignored for free shipping.</summary>
    [Range(0, 1_000_000)]
    public decimal Value { get; init; }

    /// <summary>Percent coupons: largest discount in rupees.</summary>
    [Range(1, 1_000_000)]
    public decimal? MaxDiscount { get; init; }

    /// <summary>Minimum total of the items the coupon applies to.</summary>
    [Range(0, 10_000_000)]
    public decimal MinOrderValue { get; init; }

    /// <summary>UTC. Defaults to now.</summary>
    public DateTime? StartsAt { get; init; }

    /// <summary>UTC. Empty = no end date.</summary>
    public DateTime? EndsAt { get; init; }

    [Range(1, 10_000_000)]
    public int? TotalLimit { get; init; }

    [Range(1, 1000)]
    public int? PerUserLimit { get; init; }

    /// <summary>Admin only: platform (default) or seller funded. Seller coupons are always seller funded.</summary>
    public CouponFunding FundedBy { get; init; } = CouponFunding.Platform;

    /// <summary>Admin only: the seller who funds a seller coupon.</summary>
    public long? SellerId { get; init; }

    /// <summary>Show under "Available offers" in the cart.</summary>
    public bool IsPublic { get; init; } = true;

    public bool IsActive { get; init; } = true;

    /// <summary>Limit to these categories (and their sub-categories).</summary>
    public IReadOnlyList<int>? CategoryIds { get; init; }

    /// <summary>Limit to these products.</summary>
    public IReadOnlyList<long>? ProductIds { get; init; }

    /// <summary>Admin, platform coupons: limit to these sellers.</summary>
    public IReadOnlyList<long>? SellerIds { get; init; }

    public string? RowVersion { get; init; }
}

public sealed class CouponListQuery : PagedRequest
{
    public string? Search { get; init; }

    /// <summary>live, scheduled, expired, inactive.</summary>
    public string? State { get; init; }

    /// <summary>Admin only: one seller's coupons.</summary>
    public long? SellerId { get; init; }
}

// ---------------------------------------------------------------- Responses

public sealed class CouponResponse
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? Description { get; init; }
    public CouponType Type { get; init; }
    public decimal Value { get; init; }
    public decimal? MaxDiscount { get; init; }
    public decimal MinOrderValue { get; init; }
    public DateTime StartsAt { get; init; }
    public DateTime? EndsAt { get; init; }
    public int? TotalLimit { get; init; }
    public int? PerUserLimit { get; init; }
    public int UsedCount { get; init; }
    public CouponFunding FundedBy { get; init; }
    public long? SellerId { get; init; }
    public string? SellerName { get; init; }
    public bool IsPublic { get; init; }
    public bool IsActive { get; init; }

    /// <summary>live, scheduled, expired, exhausted or inactive.</summary>
    public string State { get; init; } = string.Empty;

    /// <summary>"₹100 off", "10% off up to ₹500", "Free delivery".</summary>
    public string Summary { get; init; } = string.Empty;

    public IReadOnlyList<int>? CategoryIds { get; init; }
    public IReadOnlyList<long>? ProductIds { get; init; }
    public IReadOnlyList<long>? SellerIds { get; init; }
    public bool HasScope { get; init; }
    public DateTime CreatedAt { get; init; }
    public string? RowVersion { get; init; }
}

/// <summary>An offer shown to shoppers in the cart.</summary>
public sealed class PublicCouponResponse
{
    public string Code { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? Description { get; init; }
    public CouponType Type { get; init; }
    public string Summary { get; init; } = string.Empty;
    public decimal MinOrderValue { get; init; }
    public DateTime? EndsAt { get; init; }

    /// <summary>Seller coupons: the shop whose items it applies to.</summary>
    public string? SellerName { get; init; }
}
