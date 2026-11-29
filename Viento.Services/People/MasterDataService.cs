using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using Viento.DataAccess.IRepositories.People;
using Viento.Models.Common;
using Viento.Models.People;

namespace Viento.Services.People;

/// <summary>Countries, states and PIN codes. Cached in memory because they change rarely.</summary>
public interface IMasterDataService
{
    Task<IReadOnlyList<Country>> GetCountriesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<State>> GetStatesAsync(short? countryId, CancellationToken cancellationToken = default);
    Task<Result<PincodeInfo>> GetPincodeAsync(string pincode, CancellationToken cancellationToken = default);
}

internal sealed partial class MasterDataService(IMasterDataRepository repository, IMemoryCache cache) : IMasterDataService
{
    private static readonly TimeSpan MasterTtl = TimeSpan.FromHours(6);
    private static readonly TimeSpan PincodeTtl = TimeSpan.FromHours(1);

    public async Task<IReadOnlyList<Country>> GetCountriesAsync(CancellationToken cancellationToken = default) =>
        (await cache.GetOrCreateAsync("masters:countries", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = MasterTtl;
            return await repository.GetCountriesAsync(cancellationToken);
        }))!;

    public async Task<IReadOnlyList<State>> GetStatesAsync(short? countryId, CancellationToken cancellationToken = default) =>
        (await cache.GetOrCreateAsync($"masters:states:{countryId?.ToString() ?? "IN"}", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = MasterTtl;
            return await repository.GetStatesAsync(countryId, cancellationToken);
        }))!;

    public async Task<Result<PincodeInfo>> GetPincodeAsync(string pincode, CancellationToken cancellationToken = default)
    {
        pincode = pincode.Trim();
        if (!Pincode().IsMatch(pincode)) return Error.Validation("People.InvalidPincode", "Enter a valid 6-digit PIN code.");

        // Only found PIN codes are cached, so newly imported ones show up straight away.
        var key = $"masters:pincode:{pincode}";
        if (!cache.TryGetValue(key, out PincodeInfo? info))
        {
            info = await repository.GetPincodeAsync(pincode, cancellationToken);
            if (info is not null) cache.Set(key, info, PincodeTtl);
        }

        return info is null
            ? Error.NotFound("People.PincodeNotFound", "We could not find this PIN code. You can still enter the city and state yourself.")
            : info;
    }

    [GeneratedRegex(@"^[1-9]\d{5}$")]
    private static partial Regex Pincode();
}
