namespace Viento.Models.People;

/// <summary>Values match people.Persons.Gender.</summary>
public enum Gender : byte
{
    Male = 1,
    Female = 2,
    Other = 3,
    PreferNotToSay = 4,
}

/// <summary>Values match people.PersonAddresses.Label.</summary>
public enum AddressLabel : byte
{
    Home = 1,
    Work = 2,
    Other = 3,
}

/// <summary>Row from people.usp_Person_GetById.</summary>
public sealed class PersonRecord
{
    public long Id { get; init; }
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public Gender? Gender { get; init; }
    public DateTime? DateOfBirth { get; init; }
    public string? ProfileImageUrl { get; init; }
    public string? Email { get; init; }
    public string? AlternateMobile { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];

    public string? FullName =>
        string.IsNullOrWhiteSpace(FirstName) ? null : $"{FirstName} {LastName}".Trim();
}

/// <summary>Row from people.usp_PersonAddress_List.</summary>
public sealed class PersonAddressRecord
{
    public long Id { get; init; }
    public AddressLabel Label { get; init; }
    public string ContactName { get; init; } = string.Empty;
    public string ContactMobile { get; init; } = string.Empty;
    public bool IsDefault { get; init; }
    public string Line1 { get; init; } = string.Empty;
    public string? Line2 { get; init; }
    public string? Landmark { get; init; }
    public string City { get; init; } = string.Empty;
    public int StateId { get; init; }
    public string StateName { get; init; } = string.Empty;
    public string StateCode { get; init; } = string.Empty;
    public string Pincode { get; init; } = string.Empty;
    public string CountryCode { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
}

/// <summary>Values written by people.usp_PersonAddress_Create / _Update.</summary>
public sealed record AddressWrite(
    AddressLabel Label,
    string ContactName,
    string ContactMobileE164,
    string Line1,
    string? Line2,
    string? Landmark,
    string City,
    int StateId,
    string Pincode,
    bool IsDefault);

/// <summary>A bare location written by people.usp_Address_Save.</summary>
public sealed record AddressLocation(string Line1, string? Line2, string? Landmark, string City, int StateId, string Pincode);

public sealed record PersonWrite(
    string FirstName,
    string? LastName,
    Gender? Gender,
    DateOnly? DateOfBirth,
    string? Email,
    string? AlternateMobileE164);

public sealed class Country
{
    public short Id { get; init; }
    public string IsoCode { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string PhoneCode { get; init; } = string.Empty;
}

public sealed class State
{
    public int Id { get; init; }
    public short CountryId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? GstStateCode { get; init; }
    public bool IsUnionTerritory { get; init; }
}

public sealed class PincodeInfo
{
    public string Pincode { get; init; } = string.Empty;
    public string City { get; init; } = string.Empty;
    public string District { get; init; } = string.Empty;
    public int StateId { get; init; }
    public string StateName { get; init; } = string.Empty;
    public string StateCode { get; init; } = string.Empty;
    public bool IsServiceable { get; init; }
    public bool IsCodAvailable { get; init; }
}
