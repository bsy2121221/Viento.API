using Microsoft.Extensions.FileProviders;
using Serilog;
using Viento.API.Extensions;
using Viento.API.Middleware;
using Viento.Auth;
using Viento.DataAccess;
using Viento.Services;
using Viento.Services.Infrastructure.Storage;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, config) => config
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext());

    // ---- Services (one line per layer; each project registers its own types) ----
    builder.Services
        .AddApiHost(builder.Configuration)
        .AddVientoAuth(builder.Configuration)
        .AddDataAccess(builder.Configuration)
        .AddApplicationServices(builder.Configuration);

    var app = builder.Build();

    // ---- HTTP pipeline (order matters) ----
    app.UseMiddleware<CorrelationIdMiddleware>();
    if (app.Configuration.GetValue("SecurityHeaders:Enabled", true))
        app.UseMiddleware<SecurityHeadersMiddleware>(); // Phase 8: OWASP headers
    app.UseSerilogRequestLogging(); // outside the exception handler so it logs the final status code
    app.UseExceptionHandler();
    app.UseStatusCodePages();

    if (app.Environment.IsDevelopment())
    {
        app.UseSwagger();
        app.UseSwaggerUI(o =>
        {
            o.SwaggerEndpoint("/swagger/v1/swagger.json", "VIENTO API v1");
            o.DocumentTitle = "VIENTO API";
            o.EnablePersistAuthorization();
        });
    }
    else
    {
        app.UseHsts();
    }

    app.UseHttpsRedirection();

    // Phase 8 (performance): compress responses, except auth endpoints (they carry tokens; avoids BREACH-style leaks).
    if (app.Configuration.GetValue("Performance:ResponseCompression", true))
        app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/api/v1/auth", StringComparison.OrdinalIgnoreCase),
            branch => branch.UseResponseCompression());

    // Public uploaded files (product images etc.) served from disk in development.
    var storage = builder.Configuration.GetSection(StorageOptions.SectionName).Get<StorageOptions>() ?? new StorageOptions();
    var publicRoot = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, storage.PublicRoot));
    Directory.CreateDirectory(publicRoot);
    var publicFileCacheDays = app.Configuration.GetValue("Performance:PublicFileCacheDays", 30);
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(publicRoot),
        RequestPath = storage.PublicRequestPath,
        // Phase 8: uploaded files get unique (GUID) names, so browsers may keep them for a long time.
        OnPrepareResponse = ctx =>
        {
            if (publicFileCacheDays > 0)
                ctx.Context.Response.Headers.CacheControl = $"public, max-age={publicFileCacheDays * 86400}";
        },
    });

    app.UseCors(ApiServiceExtensions.FrontendCorsPolicy);
    app.UseAuthentication();
    app.UseRateLimiter();
    app.UseAuthorization();
    app.UseMiddleware<AdminAuditMiddleware>(); // after authentication so the admin's user id is known

    app.MapHealthChecks("/health", ApiServiceExtensions.HealthResponse()).DisableRateLimiting();
    app.MapControllers();

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "VIENTO API failed to start.");
    throw;
}
finally
{
    Log.CloseAndFlush();
}
