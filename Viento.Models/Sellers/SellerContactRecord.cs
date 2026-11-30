namespace Viento.Models.Sellers;

/// <summary>sellers.usp_Seller_GetContacts: who to notify about a seller's new orders.</summary>
public sealed class SellerContactRecord
{
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? StoreName { get; init; }
    public string? Slug { get; init; }
    public string OwnerMobileE164 { get; init; } = string.Empty;
    public string? Email { get; init; }
    public string? OwnerFirstName { get; init; }
}
