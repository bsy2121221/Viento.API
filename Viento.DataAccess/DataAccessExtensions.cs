using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Viento.DataAccess.Context;
using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories;
using Viento.DataAccess.IRepositories.Identity;
using Viento.DataAccess.IRepositories.People;
using Viento.DataAccess.Repositories;
using Viento.DataAccess.Repositories.Identity;
using Viento.DataAccess.Repositories.People;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.DataAccess.Repositories.Sellers;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.Repositories.Catalog;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.DataAccess.Repositories.Commerce;
using Viento.DataAccess.IRepositories.Fulfilment;
using Viento.DataAccess.Repositories.Fulfilment;
using Viento.DataAccess.IRepositories.Notifications;
using Viento.DataAccess.Repositories.Notifications;
using Viento.DataAccess.IRepositories.Support;
using Viento.DataAccess.Repositories.Support;
using Viento.DataAccess.IRepositories.Reviews;
using Viento.DataAccess.Repositories.Reviews;
using Viento.DataAccess.IRepositories.Content;
using Viento.DataAccess.Repositories.Content;
using Viento.DataAccess.IRepositories.Finance;
using Viento.DataAccess.Repositories.Finance;

namespace Viento.DataAccess;

public static class DataAccessExtensions
{
    public static IServiceCollection AddDataAccess(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));

        services.AddSingleton<IDbContext, DapperContext>();

        // One unit of work per request; the executor joins it while a transaction is open.
        services.AddScoped<UnitOfWork>();
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<UnitOfWork>());
        services.AddScoped<IDbSession>(sp => sp.GetRequiredService<UnitOfWork>());
        services.AddScoped<IStoredProcedureExecutor, StoredProcedureExecutor>();

        // Repositories (add each new module's repositories here).
        services.AddScoped<ISystemRepository, SystemRepository>();
        services.AddScoped<IOutboxRepository, OutboxRepository>();

        // Identity
        services.AddScoped<IOtpRepository, OtpRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IUserAccountRepository, UserAccountRepository>();
        services.AddScoped<IUserTokenRepository, UserTokenRepository>();
        services.AddScoped<IExternalLoginRepository, ExternalLoginRepository>();

        // People
        services.AddScoped<IPersonRepository, PersonRepository>();
        services.AddScoped<IPersonAddressRepository, PersonAddressRepository>();
        services.AddScoped<IMasterDataRepository, MasterDataRepository>();
        services.AddScoped<IAddressRepository, AddressRepository>();

        // Sellers
        services.AddScoped<ISellerRepository, SellerRepository>();
        services.AddScoped<IPublicSellerRepository, PublicSellerRepository>();
        services.AddScoped<ISellerPickupRepository, SellerPickupRepository>();

        // Catalog and inventory
        services.AddScoped<ICatalogMasterRepository, CatalogMasterRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IInventoryRepository, InventoryRepository>();

        // Cart, promotions, ordering and payments
        services.AddScoped<ICartRepository, CartRepository>();
        services.AddScoped<ICouponRepository, CouponRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IPaymentRepository, PaymentRepository>();

        // Fulfilment, shipping, returns and refunds
        services.AddScoped<IFulfilmentRepository, FulfilmentRepository>();
        services.AddScoped<IShippingRepository, ShippingRepository>();
        services.AddScoped<IRefundRepository, RefundRepository>();

        // Notifications
        services.AddScoped<INotificationRepository, NotificationRepository>();

        // Content
        services.AddScoped<IContentRepository, ContentRepository>();

        // Reviews
        services.AddScoped<IReviewRepository, ReviewRepository>();
        services.AddScoped<IReviewOrderLookup, ReviewOrderLookup>();
        services.AddScoped<IRatingSummaryWriter, RatingSummaryWriter>();

        // Support
        services.AddScoped<ITicketRepository, TicketRepository>();
        services.AddScoped<IContactMessageRepository, ContactMessageRepository>();

        // Finance, reporting and audit
        services.AddScoped<IFinanceRepository, FinanceRepository>();
        services.AddScoped<IFinanceOrderSource, FinanceOrderSource>();
        services.AddScoped<ICodCollectionRepository, CodCollectionRepository>();
        services.AddScoped<IMarketplaceConfigRepository, MarketplaceConfigRepository>();
        services.AddScoped<IShippingCostRepository, ShippingCostRepository>();
        services.AddScoped<IReportingRepository, ReportingRepository>();
        services.AddScoped<IAuditRepository, AuditRepository>();

        return services;
    }
}
