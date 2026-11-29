using Viento.Models.People;

namespace Viento.DataAccess.IRepositories.People;

public interface IPersonRepository
{
    Task<long> CreateAsync(string? firstName, string? lastName, string? email, long? createdBy, CancellationToken cancellationToken = default);
    Task<PersonRecord?> GetByIdAsync(long personId, CancellationToken cancellationToken = default);

    /// <summary>Throws BusinessException 404 (not found) or 409 (row version changed).</summary>
    Task<PersonRecord> UpdateAsync(long personId, PersonWrite values, byte[]? rowVersion, long updatedBy, CancellationToken cancellationToken = default);

    /// <summary>Name and email only (seller onboarding); gender, date of birth etc. are left as they are.</summary>
    Task UpdateBasicAsync(long personId, string firstName, string? lastName, string? email, long updatedBy, CancellationToken cancellationToken = default);
}

/// <summary>
/// Bare locations (people.Addresses) for modules that own the link themselves, e.g. sellers.SellerAddresses.
/// Only pass an addressId read from your own link table.
/// </summary>
public interface IAddressRepository
{
    /// <summary>Inserts when <paramref name="addressId"/> is null, otherwise updates. Returns the address id.</summary>
    Task<long> SaveAsync(long? addressId, AddressLocation location, long updatedBy, CancellationToken cancellationToken = default);
}

/// <summary>A person's address book. Every method takes the owner's PersonId; other people's entries are "not found".</summary>
public interface IPersonAddressRepository
{
    Task<IReadOnlyList<PersonAddressRecord>> ListAsync(long personId, CancellationToken cancellationToken = default);
    Task<PersonAddressRecord?> GetAsync(long personId, long personAddressId, CancellationToken cancellationToken = default);
    Task<PersonAddressRecord> CreateAsync(long personId, AddressWrite values, long createdBy, CancellationToken cancellationToken = default);
    Task<PersonAddressRecord> UpdateAsync(long personId, long personAddressId, AddressWrite values, byte[]? rowVersion, long updatedBy, CancellationToken cancellationToken = default);
    Task DeleteAsync(long personId, long personAddressId, long updatedBy, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PersonAddressRecord>> SetDefaultAsync(long personId, long personAddressId, long updatedBy, CancellationToken cancellationToken = default);
}

public interface IMasterDataRepository
{
    Task<IReadOnlyList<Country>> GetCountriesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<State>> GetStatesAsync(short? countryId, CancellationToken cancellationToken = default);
    Task<PincodeInfo?> GetPincodeAsync(string pincode, CancellationToken cancellationToken = default);
}
