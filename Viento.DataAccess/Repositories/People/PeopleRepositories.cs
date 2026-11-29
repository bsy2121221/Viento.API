using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.People;
using Viento.Models.People;

namespace Viento.DataAccess.Repositories.People;

internal sealed class PersonRepository(IStoredProcedureExecutor sp) : IPersonRepository
{
    public async Task<long> CreateAsync(string? firstName, string? lastName, string? email, long? createdBy,
        CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<long>("[people].[usp_Person_Create]",
            new { FirstName = firstName, LastName = lastName, Email = email, CreatedBy = createdBy }, cancellationToken);

    public Task<PersonRecord?> GetByIdAsync(long personId, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<PersonRecord>("[people].[usp_Person_GetById]", new { PersonId = personId }, cancellationToken);

    public async Task<PersonRecord> UpdateAsync(long personId, PersonWrite values, byte[]? rowVersion, long updatedBy,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<PersonRecord>("[people].[usp_Person_Update]", new
        {
            PersonId = personId,
            values.FirstName,
            values.LastName,
            Gender = (byte?)values.Gender,
            DateOfBirth = values.DateOfBirth?.ToDateTime(TimeOnly.MinValue),
            values.Email,
            AlternateMobile = values.AlternateMobileE164,
            RowVer = rowVersion,
            UpdatedBy = updatedBy,
        }, cancellationToken))!;

    public Task UpdateBasicAsync(long personId, string firstName, string? lastName, string? email, long updatedBy,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[people].[usp_Person_UpdateBasic]",
            new { PersonId = personId, FirstName = firstName, LastName = lastName, Email = email, UpdatedBy = updatedBy }, cancellationToken);
}

internal sealed class AddressRepository(IStoredProcedureExecutor sp) : IAddressRepository
{
    public async Task<long> SaveAsync(long? addressId, AddressLocation location, long updatedBy, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<long>("[people].[usp_Address_Save]", new
        {
            AddressId = addressId,
            location.Line1,
            location.Line2,
            location.Landmark,
            location.City,
            location.StateId,
            location.Pincode,
            UpdatedBy = updatedBy,
        }, cancellationToken);
}

internal sealed class PersonAddressRepository(IStoredProcedureExecutor sp) : IPersonAddressRepository
{
    private const string List = "[people].[usp_PersonAddress_List]";

    public Task<IReadOnlyList<PersonAddressRecord>> ListAsync(long personId, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<PersonAddressRecord>(List, new { PersonId = personId }, cancellationToken);

    public Task<PersonAddressRecord?> GetAsync(long personId, long personAddressId, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<PersonAddressRecord>(List, new { PersonId = personId, PersonAddressId = personAddressId }, cancellationToken);

    public async Task<PersonAddressRecord> CreateAsync(long personId, AddressWrite values, long createdBy,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<PersonAddressRecord>("[people].[usp_PersonAddress_Create]", new
        {
            PersonId = personId,
            Label = (byte)values.Label,
            values.ContactName,
            ContactMobile = values.ContactMobileE164,
            values.Line1,
            values.Line2,
            values.Landmark,
            values.City,
            values.StateId,
            values.Pincode,
            values.IsDefault,
            CreatedBy = createdBy,
        }, cancellationToken))!;

    public async Task<PersonAddressRecord> UpdateAsync(long personId, long personAddressId, AddressWrite values, byte[]? rowVersion,
        long updatedBy, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<PersonAddressRecord>("[people].[usp_PersonAddress_Update]", new
        {
            PersonId = personId,
            PersonAddressId = personAddressId,
            Label = (byte)values.Label,
            values.ContactName,
            ContactMobile = values.ContactMobileE164,
            values.Line1,
            values.Line2,
            values.Landmark,
            values.City,
            values.StateId,
            values.Pincode,
            values.IsDefault,
            RowVer = rowVersion,
            UpdatedBy = updatedBy,
        }, cancellationToken))!;

    public Task DeleteAsync(long personId, long personAddressId, long updatedBy, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[people].[usp_PersonAddress_Delete]",
            new { PersonId = personId, PersonAddressId = personAddressId, UpdatedBy = updatedBy }, cancellationToken);

    public Task<IReadOnlyList<PersonAddressRecord>> SetDefaultAsync(long personId, long personAddressId, long updatedBy,
        CancellationToken cancellationToken = default) =>
        sp.QueryAsync<PersonAddressRecord>("[people].[usp_PersonAddress_SetDefault]",
            new { PersonId = personId, PersonAddressId = personAddressId, UpdatedBy = updatedBy }, cancellationToken);
}

internal sealed class MasterDataRepository(IStoredProcedureExecutor sp) : IMasterDataRepository
{
    public Task<IReadOnlyList<Country>> GetCountriesAsync(CancellationToken cancellationToken = default) =>
        sp.QueryAsync<Country>("[people].[usp_Country_List]", cancellationToken: cancellationToken);

    public Task<IReadOnlyList<State>> GetStatesAsync(short? countryId, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<State>("[people].[usp_State_List]", new { CountryId = countryId }, cancellationToken);

    public Task<PincodeInfo?> GetPincodeAsync(string pincode, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<PincodeInfo>("[people].[usp_Pincode_Get]", new { Pincode = pincode }, cancellationToken);
}
