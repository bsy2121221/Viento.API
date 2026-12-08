using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Auth.Options;
using Viento.Auth.Security;
using Viento.Auth.Tokens;

namespace Viento.Auth;

public static class AuthExtensions
{
    /// <summary>JWT bearer authentication, role policies, token service and ICurrentUser.</summary>
    public static IServiceCollection AddVientoAuth(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        services.AddSingleton<ITokenService, JwtTokenService>();

        services.AddOptions<SecurityOptions>()
            .Bind(configuration.GetSection(SecurityOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<ISecureHasher, HmacSecureHasher>();
        services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // Configure the bearer handler from the validated JwtOptions (so the key is never read twice or out of sync).
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
            {
                var o = jwt.Value;
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = o.Issuer,
                    ValidateAudience = true,
                    ValidAudience = o.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = JwtTokenService.SigningKey(o),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    RoleClaimType = ClaimTypes.Role,
                    NameClaimType = VientoClaims.UserId,
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Customer, p => p.RequireRole(Roles.Customer))
            .AddPolicy(Policies.Seller, p => p.RequireRole(Roles.Seller))
            .AddPolicy(Policies.Admin, p => p.RequireRole(Roles.Admin, Roles.SuperAdmin))
            .AddPolicy(Policies.SuperAdmin, p => p.RequireRole(Roles.SuperAdmin))
            .AddPolicy(Policies.SellersReview, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.SellersReview))
            .AddPolicy(Policies.CatalogManage, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.CatalogManage))
            .AddPolicy(Policies.CatalogApprove, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.CatalogApprove))
            .AddPolicy(Policies.OrdersManage, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.OrdersManage))
            .AddPolicy(Policies.PromotionsManage, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.PromotionsManage))
            .AddPolicy(Policies.ReturnsManage, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.ReturnsManage))
            .AddPolicy(Policies.ReviewsManage, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.ReviewsManage))
            .AddPolicy(Policies.ContentManage, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.ContentManage))
            .AddPolicy(Policies.SettingsManage, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.SettingsManage))
            .AddPolicy(Policies.SupportManage, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.SupportManage))
            .AddPolicy(Policies.FinanceView, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.FinanceView))
            .AddPolicy(Policies.FinancePayout, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.FinancePayout))
            .AddPolicy(Policies.ReportsView, p => p
                .RequireRole(Roles.Admin, Roles.SuperAdmin)
                .RequireClaim(VientoClaims.Permission, Permissions.ReportsView));
        // Policies.ApprovedSeller needs the database, so Viento.Services registers it (AddApplicationServices).

        return services;
    }
}
