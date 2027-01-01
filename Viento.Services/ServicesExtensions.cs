using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Viento.Models.Common;
using Viento.Services.Diagnostics;
using Viento.Services.Identity;
using Viento.Auth.Authorization;
using Viento.Services.People;
using Viento.Services.Sellers;
using Viento.Services.Catalog;
using Viento.Services.Commerce;
using Viento.Services.Fulfilment;
using Viento.Services.Infrastructure;
using Viento.Services.Infrastructure.Messaging;
using Viento.Services.Infrastructure.Outbox;
using Viento.Services.Infrastructure.Storage;
using Viento.Services.Notifications;
using Viento.Services.Support;
using Viento.Services.Reviews;
using Viento.Services.Content;
using Viento.Services.Finance;

namespace Viento.Services;

public static class ServicesExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IClock, SystemClock>();

        // Infrastructure adapters. SMS: console until the DLT template is approved.
        // Email: Console in development, Smtp in production (Hostinger: smtp.hostinger.com, admin@vientobazar.com).
        services.AddSingleton<ISmsSender, ConsoleSmsSender>();
        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.SectionName));
        var emailSettings = configuration.GetSection(EmailOptions.SectionName).Get<EmailOptions>() ?? new EmailOptions();
        if (emailSettings.IsSmtp)
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
        else
            services.AddSingleton<IEmailSender, ConsoleEmailSender>();

        // WhatsApp: OTP (admin setting otp.whatsappEnabled, authentication template) and marketplace notifications
        // (Channel 4 templates + WhatsApp:Meta:NotificationTemplates). Same provider, Meta credentials and HTTP settings.
        services.Configure<WhatsAppOptions>(configuration.GetSection(WhatsAppOptions.SectionName));
        var whatsApp = configuration.GetSection(WhatsAppOptions.SectionName).Get<WhatsAppOptions>() ?? new WhatsAppOptions();
        if (whatsApp.IsMeta)
        {
            void ConfigureMeta(HttpClient c)
            {
                c.BaseAddress = new Uri(whatsApp.Meta.BaseUrl.TrimEnd('/') + "/");
                c.Timeout = TimeSpan.FromSeconds(15);
            }
            services.AddHttpClient<IWhatsAppOtpSender, MetaWhatsAppOtpSender>(ConfigureMeta);
            services.AddHttpClient<IWhatsAppNotificationSender, MetaWhatsAppNotificationSender>(ConfigureMeta);
        }
        else
        {
            services.AddSingleton<IWhatsAppOtpSender, ConsoleWhatsAppOtpSender>();
            services.AddSingleton<IWhatsAppNotificationSender, ConsoleWhatsAppNotificationSender>();
        }
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.AddSingleton<IFileStorage, LocalFileStorage>();

        // Outbox
        services.Configure<OutboxOptions>(configuration.GetSection(OutboxOptions.SectionName));
        services.AddHostedService<OutboxDispatcher>();

        // Notifications: templates, in-app bell, delivery logs, preferences. Every module queues "Notifications.Send".
        services.Configure<NotificationOptions>(configuration.GetSection(NotificationOptions.SectionName));
        services.AddScoped<INotificationTemplateCache, NotificationTemplateCache>();
        services.AddScoped<INotificationDispatcher, NotificationDispatcher>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<INotificationAdminService, NotificationAdminService>();
        services.AddScoped<IOutboxMessageHandler, NotificationSendHandler>();

        // Content: banners, home sections, CMS pages, platform settings
        services.Configure<ContentOptions>(configuration.GetSection(ContentOptions.SectionName));
        services.AddSingleton<IContentCache, ContentCache>();
        services.AddScoped<ContentService>();
        services.AddScoped<IContentService>(sp => sp.GetRequiredService<ContentService>());
        services.AddScoped<IPlatformSettings>(sp => sp.GetRequiredService<ContentService>());
        services.AddScoped<IContentAdminService, ContentAdminService>();

        // Reviews, ratings and product Q&A
        services.Configure<ReviewOptions>(configuration.GetSection(ReviewOptions.SectionName));
        services.AddScoped<IReviewService, ReviewService>();

        // Support tickets (buyer/seller <-> admin)
        services.Configure<SupportOptions>(configuration.GetSection(SupportOptions.SectionName));
        services.AddScoped<ITicketService, TicketService>();
        services.AddScoped<IContactService, ContactService>();
        services.AddScoped<IOutboxMessageHandler, AdminAlertHandler>();
        services.AddHostedService<SupportMaintenanceWorker>();

        // Finance (commission, seller ledger, TCS, settlements), dashboards, reports and the audit log
        services.Configure<FinanceOptions>(configuration.GetSection(FinanceOptions.SectionName));
        services.AddScoped<IFinanceService, FinanceService>();
        services.AddSingleton<MarketplaceSettingsCache>();
        services.AddScoped<IMarketplaceSettingsService, MarketplaceSettingsService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddHostedService<FinanceMaintenanceWorker>();

        // Business services (add each module's services here).
        services.AddScoped<ISystemService, SystemService>();
        services.AddMemoryCache();

        // Identity
        services.Configure<OtpOptions>(configuration.GetSection(OtpOptions.SectionName));
        services.Configure<SuperAdminBootstrapOptions>(configuration.GetSection(SuperAdminBootstrapOptions.SectionName));
        services.AddScoped<IOtpService, OtpService>();
        services.AddScoped<AuthService>();
        services.AddScoped<IAuthService>(sp => sp.GetRequiredService<AuthService>());
        services.AddScoped<ISessionStarter>(sp => sp.GetRequiredService<AuthService>());

        // Password, email sign-up / verification, forgot password, Google and Facebook (admin settings group "login")
        services.Configure<AccountOptions>(configuration.GetSection(AccountOptions.SectionName));
        services.AddScoped<IAccountService, AccountService>();
        services.AddSingleton<IGoogleTokenValidator, GoogleTokenValidator>();
        var accountSettings = configuration.GetSection(AccountOptions.SectionName).Get<AccountOptions>() ?? new AccountOptions();
        services.AddHttpClient<IFacebookTokenValidator, FacebookTokenValidator>(c =>
        {
            c.BaseAddress = new Uri(accountSettings.Facebook.GraphBaseUrl.TrimEnd('/') + "/");
            c.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddScoped<IAdminAccountService, AdminAccountService>();
        services.AddHostedService<SuperAdminBootstrapper>();

        // People
        services.AddScoped<IProfileService, ProfileService>();
        services.AddScoped<IAddressService, AddressService>();
        services.AddScoped<IMasterDataService, MasterDataService>();

        // Sellers
        services.Configure<SellerOptions>(configuration.GetSection(SellerOptions.SectionName));
        services.AddScoped<ISellerOnboardingService, SellerOnboardingService>();
        services.AddScoped<ISellerReviewService, SellerReviewService>();
        services.AddScoped<IOutboxMessageHandler, SellerStatusChangedHandler>();
        services.AddSingleton<IBankAccountProtector, BankAccountProtector>();
        services.AddScoped<IAuthorizationHandler, ApprovedSellerHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.ApprovedSeller, p => p
                .RequireRole(Roles.Seller)
                .AddRequirements(new ApprovedSellerRequirement()));

        // Catalog and inventory
        services.Configure<CatalogOptions>(configuration.GetSection(CatalogOptions.SectionName));
        services.AddScoped<ICategoryCache, CategoryCache>();
        services.AddScoped<ICatalogAdminService, CatalogAdminService>();
        // Phase 8: public reads go through a short, bounded cache (Catalog:PublicCacheSeconds, 0 = off).
        services.AddSingleton<PublicCatalogCache>();
        services.AddScoped<StorefrontService>();
        services.AddScoped<IStorefrontService, CachedStorefrontService>();
        services.Configure<Viento.Services.Seo.SeoOptions>(configuration.GetSection(Viento.Services.Seo.SeoOptions.SectionName));
        services.AddScoped<Viento.Services.Seo.ISitemapService, Viento.Services.Seo.SitemapService>(); // Phase 8
        services.AddScoped<ISellerProductService, SellerProductService>();
        services.AddScoped<IProductModerationService, ProductModerationService>();
        services.AddScoped<IInventoryService, InventoryService>();
        services.AddScoped<IOutboxMessageHandler, ProductStatusChangedHandler>();

        // Cart, promotions, checkout, payments and orders
        services.Configure<CheckoutOptions>(configuration.GetSection(CheckoutOptions.SectionName));
        services.Configure<PaymentOptions>(configuration.GetSection(PaymentOptions.SectionName));
        services.AddScoped<CouponService>();
        services.AddScoped<ICouponService>(sp => sp.GetRequiredService<CouponService>());
        services.AddScoped<ICouponLoader>(sp => sp.GetRequiredService<CouponService>());
        services.AddScoped<CartService>();
        services.AddScoped<ICartService>(sp => sp.GetRequiredService<CartService>());
        services.AddScoped<ICartReader>(sp => sp.GetRequiredService<CartService>());
        services.AddScoped<IOrderPlacer, OrderPlacer>();
        services.AddScoped<ICheckoutService, CheckoutService>();
        services.AddScoped<IPaymentService, PaymentService>();
        services.AddScoped<IOrderService, OrderService>();
        services.AddScoped<IOutboxMessageHandler, OrderPlacedHandler>();
        services.AddHostedService<CheckoutMaintenanceWorker>();

        var payments = configuration.GetSection(PaymentOptions.SectionName).Get<PaymentOptions>() ?? new PaymentOptions();
        if (payments.IsRazorpay)
            services.AddHttpClient<IPaymentGateway, RazorpayGateway>(c =>
            {
                c.BaseAddress = new Uri(payments.Razorpay.BaseUrl.TrimEnd('/') + "/");
                c.Timeout = TimeSpan.FromSeconds(20);
            });
        else
            services.AddSingleton<IPaymentGateway, SimulatedGateway>();

        // Fulfilment, shipping, cancellations, returns, refunds and GST documents
        services.Configure<FulfilmentOptions>(configuration.GetSection(FulfilmentOptions.SectionName));
        services.Configure<ShippingOptions>(configuration.GetSection(ShippingOptions.SectionName));
        services.AddScoped<GstDocumentService>();
        services.AddScoped<IGstDocumentService>(sp => sp.GetRequiredService<GstDocumentService>());
        services.AddScoped<IGstDocumentIssuer>(sp => sp.GetRequiredService<GstDocumentService>());
        services.AddScoped<RefundService>();
        services.AddScoped<IRefundService>(sp => sp.GetRequiredService<RefundService>());
        services.AddScoped<IRefundCreator>(sp => sp.GetRequiredService<RefundService>());
        services.AddScoped<ShipmentBooker>();
        services.AddScoped<ISellerPickupService, SellerPickupService>();
        services.Configure<ShippingCostOptions>(configuration.GetSection(ShippingCostOptions.SectionName));
        services.AddScoped<IShippingCostService, ShippingCostService>();
        services.AddScoped<IFulfilmentService, FulfilmentService>();
        services.AddScoped<IReturnService, ReturnService>();
        services.AddScoped<IOutboxMessageHandler, DirectNoticeHandler>();
        services.AddHostedService<FulfilmentMaintenanceWorker>();

        var shippingSettings = configuration.GetSection(ShippingOptions.SectionName).Get<ShippingOptions>() ?? new ShippingOptions();
        if (shippingSettings.IsShiprocket)
            services.AddHttpClient<IShippingProvider, ShiprocketProvider>(c =>
            {
                c.BaseAddress = new Uri(shippingSettings.Shiprocket.BaseUrl.TrimEnd('/') + "/");
                c.Timeout = TimeSpan.FromSeconds(30);
            });
        else if (shippingSettings.IsNone)
            services.AddSingleton<IShippingProvider, NoShippingProvider>();
        else
            services.AddSingleton<IShippingProvider, SimulatedShippingProvider>();

        // Encrypts bank account numbers. Persist the key ring outside the app folder in production (see DataProtection:KeysPath).
        var dataProtection = services.AddDataProtection().SetApplicationName("Viento");
        var keysPath = configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(keysPath)) dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));

        return services;
    }
}
