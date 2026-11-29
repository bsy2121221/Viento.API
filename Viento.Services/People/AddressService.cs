using Viento.DataAccess.IRepositories.People;
using Viento.Models.Common;
using Viento.Models.People;

namespace Viento.Services.People;

/// <summary>The signed-in user's address book. The owner always comes from the token, never from the request.</summary>
public interface IAddressService
{
    Task<Result<IReadOnlyList<AddressResponse>>> ListAsync(long userId, CancellationToken cancellationToken = default);
    Task<Result<AddressResponse>> GetAsync(long userId, long addressId, CancellationToken cancellationToken = default);
    Task<Result<AddressResponse>> CreateAsync(long userId, SaveAddressRequest request, CancellationToken cancellationToken = default);
    Task<Result<AddressResponse>> UpdateAsync(long userId, long addressId, SaveAddressRequest request, CancellationToken cancellationToken = default);
    Task<Result> DeleteAsync(long userId, long addressId, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<AddressResponse>>> SetDefaultAsync(long userId, long addressId, CancellationToken cancellationToken = default);
}

internal sealed class AddressService(IProfileService profiles, IPersonAddressRepository addresses) : IAddressService
{
    private static readonly Error NotFound = Error.NotFound("People.AddressNotFound", "Address not found.");

    public async Task<Result<IReadOnlyList<AddressResponse>>> ListAsync(long userId, CancellationToken cancellationToken = default)
    {
        var personId = await profiles.EnsurePersonIdAsync(userId, cancellationToken);
        if (personId.IsFailure) return personId.Error;

        var rows = await addresses.ListAsync(personId.Value, cancellationToken);
        return Result.Success<IReadOnlyList<AddressResponse>>(rows.Select(Map).ToList());
    }

    public async Task<Result<AddressResponse>> GetAsync(long userId, long addressId, CancellationToken cancellationToken = default)
    {
        var personId = await profiles.EnsurePersonIdAsync(userId, cancellationToken);
        if (personId.IsFailure) return personId.Error;

        var row = await addresses.GetAsync(personId.Value, addressId, cancellationToken);
        return row is null ? NotFound : Map(row);
    }

    public async Task<Result<AddressResponse>> CreateAsync(long userId, SaveAddressRequest request, CancellationToken cancellationToken = default)
    {
        var values = ToWrite(request);
        if (values.IsFailure) return values.Error;

        var personId = await profiles.EnsurePersonIdAsync(userId, cancellationToken);
        if (personId.IsFailure) return personId.Error;

        return Map(await addresses.CreateAsync(personId.Value, values.Value, userId, cancellationToken));
    }

    public async Task<Result<AddressResponse>> UpdateAsync(long userId, long addressId, SaveAddressRequest request,
        CancellationToken cancellationToken = default)
    {
        var values = ToWrite(request);
        if (values.IsFailure) return values.Error;

        var personId = await profiles.EnsurePersonIdAsync(userId, cancellationToken);
        if (personId.IsFailure) return personId.Error;

        return Map(await addresses.UpdateAsync(personId.Value, addressId, values.Value, RowVersion.Decode(request.RowVersion), userId, cancellationToken));
    }

    public async Task<Result> DeleteAsync(long userId, long addressId, CancellationToken cancellationToken = default)
    {
        var personId = await profiles.EnsurePersonIdAsync(userId, cancellationToken);
        if (personId.IsFailure) return personId.Error;

        await addresses.DeleteAsync(personId.Value, addressId, userId, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<AddressResponse>>> SetDefaultAsync(long userId, long addressId, CancellationToken cancellationToken = default)
    {
        var personId = await profiles.EnsurePersonIdAsync(userId, cancellationToken);
        if (personId.IsFailure) return personId.Error;

        var rows = await addresses.SetDefaultAsync(personId.Value, addressId, userId, cancellationToken);
        return Result.Success<IReadOnlyList<AddressResponse>>(rows.Select(Map).ToList());
    }

    private static Result<AddressWrite> ToWrite(SaveAddressRequest r)
    {
        if (!Enum.IsDefined(r.Label)) return Error.Validation("People.InvalidLabel", "Choose Home, Work or Other.");

        var mobile = PhoneNumber.Create(r.ContactMobile);
        if (mobile.IsFailure) return Error.Validation("People.InvalidContactMobile", "Enter a valid 10-digit mobile number for delivery updates.");

        return new AddressWrite(r.Label, r.ContactName.Trim(), mobile.Value.E164, r.Line1.Trim(), r.Line2?.Trim(), r.Landmark?.Trim(),
            r.City.Trim(), r.StateId, r.Pincode.Trim(), r.IsDefault);
    }

    private static AddressResponse Map(PersonAddressRecord r) => new()
    {
        Id = r.Id,
        Label = r.Label,
        ContactName = r.ContactName,
        ContactMobile = PhoneNumber.TryParse(r.ContactMobile, out var m) ? m.National : r.ContactMobile,
        Line1 = r.Line1,
        Line2 = r.Line2,
        Landmark = r.Landmark,
        City = r.City,
        StateId = r.StateId,
        StateName = r.StateName,
        StateCode = r.StateCode,
        Pincode = r.Pincode,
        CountryCode = r.CountryCode,
        IsDefault = r.IsDefault,
        RowVersion = RowVersion.Encode(r.RowVer),
    };
}
