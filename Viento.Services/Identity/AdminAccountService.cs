using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.Auth.Authorization;
using Viento.Auth.Security;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories.Identity;
using Viento.DataAccess.IRepositories.People;
using Viento.Models.Common;
using Viento.Models.Identity;

namespace Viento.Services.Identity;

public interface IAdminAccountService
{
    /// <summary>Creates an Admin or SuperAdmin. Only SuperAdmins may call this (enforced by the controller policy).</summary>
    Task<Result<CreatedAdminResponse>> CreateAdminAsync(CreateAdminRequest request, long? createdBy, CancellationToken cancellationToken = default);
}

internal sealed class AdminAccountService(
    IUserRepository users,
    IPersonRepository persons,
    IUnitOfWork unitOfWork,
    IPasswordHasher passwords) : IAdminAccountService
{
    public async Task<Result<CreatedAdminResponse>> CreateAdminAsync(CreateAdminRequest request, long? createdBy,
        CancellationToken cancellationToken = default)
    {
        if (request.Role is not (Roles.Admin or Roles.SuperAdmin))
            return Error.Validation("Identity.InvalidAdminRole", "Role must be Admin or SuperAdmin.");

        var weak = passwords.CheckStrength(request.Password);
        if (weak is not null) return Error.Validation("Identity.WeakPassword", weak);

        var mobile = PhoneNumber.Create(request.Mobile);
        if (mobile.IsFailure) return mobile.Error;

        var email = request.Email.Trim().ToLowerInvariant();
        var hash = passwords.Hash(request.Password);

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var personId = await persons.CreateAsync(request.FirstName, request.LastName, email, createdBy, cancellationToken);
            var userId = await users.CreateAdminAsync(email, mobile.Value.E164, hash, personId, request.Role, createdBy, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return new CreatedAdminResponse(userId, email, request.Role);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }
}

/// <summary>Bound from "Bootstrap:SuperAdmin". Set these as environment variables in production, e.g. Bootstrap__SuperAdmin__Password.</summary>
public sealed class SuperAdminBootstrapOptions
{
    public const string SectionName = "Bootstrap:SuperAdmin";

    public string? Email { get; set; }
    public string? Mobile { get; set; }
    public string? Password { get; set; }
    public string FirstName { get; set; } = "Super";
    public string? LastName { get; set; } = "Admin";
}

/// <summary>
/// First run only: if no admin exists yet and Bootstrap:SuperAdmin is configured, creates that SuperAdmin.
/// Does nothing once any admin exists, so the settings can stay in place. Never stops the API from starting.
/// </summary>
internal sealed class SuperAdminBootstrapper(
    IServiceScopeFactory scopeFactory,
    IOptions<SuperAdminBootstrapOptions> options,
    ILogger<SuperAdminBootstrapper> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.Email) || string.IsNullOrWhiteSpace(o.Password) || string.IsNullOrWhiteSpace(o.Mobile))
            return;

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            if (await users.AnyAdminExistsAsync(cancellationToken)) return;

            var service = scope.ServiceProvider.GetRequiredService<IAdminAccountService>();
            var result = await service.CreateAdminAsync(new CreateAdminRequest
            {
                Email = o.Email,
                Mobile = o.Mobile,
                Password = o.Password,
                FirstName = o.FirstName,
                LastName = o.LastName,
                Role = Roles.SuperAdmin,
            }, null, cancellationToken);

            if (result.IsSuccess)
                logger.LogWarning("Bootstrap SuperAdmin {Email} created (user {UserId}).", result.Value.Email, result.Value.UserId);
            else
                logger.LogError("Bootstrap SuperAdmin not created: {Error}", result.Error.Message);
        }
        catch (Exception ex)
        {
            // Typically the Phase 1 database script has not been run yet.
            logger.LogWarning("Bootstrap SuperAdmin skipped: {Message}", ex.Message);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
