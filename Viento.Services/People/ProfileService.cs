using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories.Identity;
using Viento.DataAccess.IRepositories.People;
using Viento.Models.Common;
using Viento.Models.People;

namespace Viento.Services.People;

public interface IProfileService
{
    Task<Result<ProfileResponse>> GetAsync(long userId, CancellationToken cancellationToken = default);
    Task<Result<ProfileResponse>> UpdateAsync(long userId, UpdateProfileRequest request, CancellationToken cancellationToken = default);

    /// <summary>The user's PersonId, creating an empty person first if the user has none.</summary>
    Task<Result<long>> EnsurePersonIdAsync(long userId, CancellationToken cancellationToken = default);
}

internal sealed class ProfileService(
    IUserRepository users,
    IPersonRepository persons,
    IUnitOfWork unitOfWork) : IProfileService
{
    private static readonly Error UserNotFound = Error.NotFound("Identity.UserNotFound", "Account not found.");

    public async Task<Result<ProfileResponse>> GetAsync(long userId, CancellationToken cancellationToken = default)
    {
        var auth = await users.GetAuthByIdAsync(userId, cancellationToken);
        if (auth is null) return UserNotFound;

        var person = auth.User.PersonId is { } personId ? await persons.GetByIdAsync(personId, cancellationToken) : null;
        return Map(auth.User.Id, auth.User.MobileE164, auth.User.CreatedAt, person);
    }

    public async Task<Result<ProfileResponse>> UpdateAsync(long userId, UpdateProfileRequest request, CancellationToken cancellationToken = default)
    {
        string? alternate = null;
        if (!string.IsNullOrWhiteSpace(request.AlternateMobile))
        {
            var phone = PhoneNumber.Create(request.AlternateMobile);
            if (phone.IsFailure) return Error.Validation("People.InvalidAlternateMobile", "Enter a valid 10-digit alternate mobile number.");
            alternate = phone.Value.E164;
        }

        var auth = await users.GetAuthByIdAsync(userId, cancellationToken);
        if (auth is null) return UserNotFound;
        if (alternate == auth.User.MobileE164)
            return Error.Validation("People.AlternateSameAsMobile", "The alternate number must be different from your login number.");

        var personId = await EnsurePersonIdAsync(userId, cancellationToken);
        if (personId.IsFailure) return personId.Error;

        var updated = await persons.UpdateAsync(personId.Value, new PersonWrite(
            request.FirstName.Trim(),
            request.LastName?.Trim(),
            request.Gender,
            request.DateOfBirth,
            request.Email?.Trim().ToLowerInvariant(),
            alternate), RowVersion.Decode(request.RowVersion), userId, cancellationToken);

        return Map(auth.User.Id, auth.User.MobileE164, auth.User.CreatedAt, updated);
    }

    public async Task<Result<long>> EnsurePersonIdAsync(long userId, CancellationToken cancellationToken = default)
    {
        var auth = await users.GetAuthByIdAsync(userId, cancellationToken);
        if (auth is null) return UserNotFound;
        if (auth.User.PersonId is { } existing) return existing;

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var personId = await persons.CreateAsync(null, null, auth.User.Email, userId, cancellationToken);
            await users.SetPersonAsync(userId, personId, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return personId;
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private static ProfileResponse Map(long userId, string? mobileE164, DateTime createdAt, PersonRecord? person) => new()
    {
        UserId = userId,
        Mobile = PhoneNumber.TryParse(mobileE164, out var m) ? m.National : mobileE164 ?? string.Empty,
        FirstName = person?.FirstName,
        LastName = person?.LastName,
        Gender = person?.Gender,
        DateOfBirth = person?.DateOfBirth is { } dob ? DateOnly.FromDateTime(dob) : null,
        Email = person?.Email,
        AlternateMobile = PhoneNumber.TryParse(person?.AlternateMobile, out var alt) ? alt.National : null,
        ProfileImageUrl = person?.ProfileImageUrl,
        IsProfileComplete = !string.IsNullOrWhiteSpace(person?.FirstName),
        MemberSince = createdAt,
        RowVersion = person is null ? null : RowVersion.Encode(person.RowVer),
    };
}
