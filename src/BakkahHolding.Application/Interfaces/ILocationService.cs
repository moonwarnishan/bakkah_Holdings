using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

/// <summary>
/// Bundles Country/State/City admin CRUD plus the cascading lookups used by dropdowns,
/// mirroring how the admin Locations controller already treats these three as one unit.
/// </summary>
public interface ILocationService
{
    // Countries
    Task<(IEnumerable<Country> Countries, int TotalItems, int TotalPages)> GetCountriesPagedAsync(string? search, int page, int pageSize = 10);
    Task<Country?> GetCountryByIdAsync(int id);
    Task<IEnumerable<Country>> GetAllCountriesAsync();
    Task CreateCountryAsync(Country country);
    Task<bool> UpdateCountryAsync(int id, Country country);
    Task<bool> SoftDeleteCountryAsync(int id, string? deletedBy);

    // States
    Task<(IEnumerable<State> States, int TotalItems, int TotalPages)> GetStatesPagedAsync(int? countryId, string? search, int page, int pageSize = 10);
    Task<State?> GetStateByIdAsync(int id);
    Task<IEnumerable<State>> GetAllStatesAsync();
    Task CreateStateAsync(State state);
    Task<bool> UpdateStateAsync(int id, State state);
    Task<bool> SoftDeleteStateAsync(int id, string? deletedBy);

    // Cities
    Task<(IEnumerable<City> Cities, int TotalItems, int TotalPages)> GetCitiesPagedAsync(int? stateId, int? countryId, string? search, int page, int pageSize = 10);
    Task<City?> GetCityByIdAsync(int id);
    Task CreateCityAsync(City city);
    Task<bool> UpdateCityAsync(int id, City city);
    Task<bool> SoftDeleteCityAsync(int id, string? deletedBy);

    // Cascading lookups (used by both this area's own dropdowns and other admin screens)
    Task<IEnumerable<State>> GetActiveStatesByCountryAsync(int countryId);
    Task<IEnumerable<City>> GetActiveCitiesByStateAsync(int stateId);
}
