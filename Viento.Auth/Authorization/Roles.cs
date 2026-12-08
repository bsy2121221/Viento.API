namespace Viento.Auth.Authorization;

/// <summary>Role names. Must match the rows seeded into [identity].[Roles] in Phase 1.</summary>
public static class Roles
{
    public const string Customer = "Customer";
    public const string Seller = "Seller";
    public const string Admin = "Admin";
    public const string SuperAdmin = "SuperAdmin";
}

/// <summary>Authorization policy names used with [Authorize(Policy = ...)].</summary>
public static class Policies
{
    public const string Customer = "Customer";
    public const string Seller = "Seller";
    public const string Admin = "Admin";
    public const string SuperAdmin = "SuperAdmin";

    /// <summary>Seller whose account is Approved right now (checked against the database on every request, not only the token).</summary>
    public const string ApprovedSeller = "ApprovedSeller";

    /// <summary>Admin with the sellers.review permission.</summary>
    public const string SellersReview = "SellersReview";

    /// <summary>Admin with the catalog.manage permission (categories, brands, attributes).</summary>
    public const string CatalogManage = "CatalogManage";

    /// <summary>Admin with the catalog.approve permission (product moderation).</summary>
    public const string CatalogApprove = "CatalogApprove";

    /// <summary>Admin with the orders.manage permission (view all orders).</summary>
    public const string OrdersManage = "OrdersManage";

    /// <summary>Admin with the promotions.manage permission (coupons).</summary>
    public const string PromotionsManage = "PromotionsManage";

    /// <summary>Admin with the returns.manage permission (returns, refunds and stuck payments).</summary>
    public const string ReturnsManage = "ReturnsManage";

    /// <summary>Admin with the reviews.manage permission (review and Q&amp;A moderation).</summary>
    public const string ReviewsManage = "ReviewsManage";

    /// <summary>Admin with the content.manage permission (banners, home sections, pages, notification templates).</summary>
    public const string ContentManage = "ContentManage";

    /// <summary>Admin with the settings.manage permission (platform settings; SuperAdmin by default).</summary>
    public const string SettingsManage = "SettingsManage";

    /// <summary>Admin with the support.manage permission (support tickets).</summary>
    public const string SupportManage = "SupportManage";

    /// <summary>Admin with the finance.view permission (commission rules, seller ledger, settlements, COD remittances).</summary>
    public const string FinanceView = "FinanceView";

    /// <summary>Admin with the finance.payout permission (change commission rules, adjustments, generate and pay settlements; SuperAdmin by default).</summary>
    public const string FinancePayout = "FinancePayout";

    /// <summary>Admin with the reports.view permission (dashboards and reports).</summary>
    public const string ReportsView = "ReportsView";
}

/// <summary>Admin permission codes. Must match the rows seeded into [identity].[Permissions].</summary>
public static class Permissions
{
    public const string SellersReview = "sellers.review";
    public const string CatalogManage = "catalog.manage";
    public const string CatalogApprove = "catalog.approve";
    public const string OrdersManage = "orders.manage";
    public const string PromotionsManage = "promotions.manage";
    public const string ReturnsManage = "returns.manage";
    public const string ReviewsManage = "reviews.manage";
    public const string ContentManage = "content.manage";
    public const string SettingsManage = "settings.manage";
    public const string SupportManage = "support.manage";
    public const string FinanceView = "finance.view";
    public const string FinancePayout = "finance.payout";
    public const string ReportsView = "reports.view";
}

/// <summary>Custom claim types issued in the access token.</summary>
public static class VientoClaims
{
    public const string UserId = "uid";
    public const string Mobile = "mobile";
    public const string Permission = "perm";
    public const string SellerId = "sid";
}
