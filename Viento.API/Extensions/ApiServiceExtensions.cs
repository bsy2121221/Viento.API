using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using Viento.API.Common;
using Viento.API.Middleware;

namespace Viento.API.Extensions;

public static class ApiServiceExtensions
{
    public const string FrontendCorsPolicy = "Frontend";

    public static IServiceCollection AddApiHost(this IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddControllers()
            .AddJsonOptions(o =>
            {
                o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
                o.JsonSerializerOptions.Converters.Add(new UtcDateTimeConverter());
                o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            });

        // Model validation errors ([Required] etc.) use the same ProblemDetails shape with code "Common.Validation".
        services.Configure<ApiBehaviorOptions>(o =>
        {
            o.InvalidModelStateResponseFactory = context =>
            {
                var problem = new ValidationProblemDetails(context.ModelState)
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Validation failed",
                    Detail = "One or more fields are invalid.",
                    Instance = context.HttpContext.Request.Path,
                };
                problem.Extensions["code"] = "Common.Validation";
                problem.Extensions["correlationId"] = context.HttpContext.TraceIdentifier;
                return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
            };
        });

        services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
        {
            ctx.ProblemDetails.Extensions["correlationId"] = ctx.HttpContext.TraceIdentifier;
        });
        services.AddExceptionHandler<GlobalExceptionHandler>();

        services.AddSwagger();
        services.AddFrontendCors(configuration);
        services.AddRateLimits(configuration);

        // Phase 8 (performance): Brotli/Gzip for JSON. Switched on in Program.cs by Performance:ResponseCompression.
        services.AddResponseCompression(o =>
        {
            o.EnableForHttps = true;
            o.Providers.Add<BrotliCompressionProvider>();
            o.Providers.Add<GzipCompressionProvider>();
            o.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(["application/problem+json", "image/svg+xml"]);
        });
        services.Configure<BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
        services.Configure<GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);

        services.AddHealthChecks().AddCheck<SqlServerHealthCheck>("sql", tags: ["ready"]);

        return services;
    }

    private static void AddSwagger(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "VIENTO Marketplace API",
                Version = "v1",
                Description = "Click **Authorize** and paste an access token (from POST /api/v1/dev/token in Development) to call protected endpoints.",
            });

            c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Paste the access token only (without the word Bearer).",
            });
            c.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("Bearer", document)] = [],
            });

            var xml = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
            if (File.Exists(xml)) c.IncludeXmlComments(xml);
        });
    }

    private static void AddFrontendCors(this IServiceCollection services, IConfiguration configuration)
    {
        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        services.AddCors(o => o.AddPolicy(FrontendCorsPolicy, p => p
            .WithOrigins(origins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials() // needed for the httpOnly refresh-token cookie
            .WithExposedHeaders(CorrelationIdMiddleware.HeaderName)));
    }

    private static void AddRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("RateLimiting");
        var globalPerMinute = section.GetValue("GlobalPerMinute", 300);
        var otpPerWindow = section.GetValue("OtpPerWindow", 5);
        var otpWindowMinutes = section.GetValue("OtpWindowMinutes", 10);
        var authPerMinute = section.GetValue("AuthPerMinute", 20);
        var checkoutPerMinute = section.GetValue("CheckoutPerMinute", 30);

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // Every request: per client IP.
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                RateLimitPartition.GetFixedWindowLimiter(ClientIp(ctx), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = globalPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                }));

            o.AddPolicy(RateLimitPolicies.Otp, ctx =>
                RateLimitPartition.GetFixedWindowLimiter(ClientIp(ctx), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = otpPerWindow,
                    Window = TimeSpan.FromMinutes(otpWindowMinutes),
                }));

            o.AddPolicy(RateLimitPolicies.Auth, ctx =>
                RateLimitPartition.GetSlidingWindowLimiter(ClientIp(ctx), _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = authPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 6,
                }));

            o.AddPolicy(RateLimitPolicies.Checkout, ctx =>
                RateLimitPartition.GetSlidingWindowLimiter(ClientIp(ctx), _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = checkoutPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 6,
                }));

            o.OnRejected = async (context, token) =>
            {
                var http = context.HttpContext;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    http.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();

                var problem = ErrorHttpMapper.ToProblemDetails(
                    Viento.Models.Common.Error.TooManyRequests("Common.RateLimited", "Too many requests. Please wait a moment and try again."), http);
                http.Response.ContentType = "application/problem+json";
                await http.Response.WriteAsJsonAsync(problem, token);
            };
        });
    }

    // Behind a proxy (Azure App Service), enable ForwardedHeaders so this is the real client IP.
    private static string ClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>JSON body for /health: overall status plus each check.</summary>
    public static HealthCheckOptions HealthResponse() => new()
    {
        ResponseWriter = async (context, report) =>
        {
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new
            {
                status = report.Status.ToString(),
                durationMs = (int)report.TotalDuration.TotalMilliseconds,
                checks = report.Entries.Select(e => new
                {
                    name = e.Key,
                    status = e.Value.Status.ToString(),
                    description = e.Value.Description,
                }),
            });
        },
        ResultStatusCodes =
        {
            [HealthStatus.Healthy] = StatusCodes.Status200OK,
            [HealthStatus.Degraded] = StatusCodes.Status200OK,
            [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
        },
    };
}
