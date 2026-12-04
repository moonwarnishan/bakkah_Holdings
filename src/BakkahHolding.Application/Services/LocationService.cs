using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class LocationService : ILocationService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISlugService _slugService;

    public LocationService(IUnitOfWork unitOfWork, ISlugService slugService)
    {
        _unitOfWork = unitOfWork;
        _slugService = slugService;
    }

    // --- Countries ---

    public async Task<(IEnumerable<Country> Countries, int TotalItems, int TotalPages)> GetCountriesPagedAsync(string? search, int page, int pageSize = 10)
    {
        var query = _unitOfWork.Countries.Query().AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(c => c.Name.Contains(search) || (c.Code != null && c.Code.Contains(search)));
        }

        var totalItems = await query.CountAsync();
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        var countries = await query
            .OrderBy(c => c.Order)
            .ThenBy(c => c.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (countries, totalItems, totalPages);
    }

    public async Task<Country?> GetCountryByIdAsync(int id) => await _unitOfWork.Countries.GetByIdAsync(id);

    public async Task<IEnumerable<Country>> GetAllCountriesAsync() =>
        await _unitOfWork.Countries.Query().OrderBy(c => c.Name).ToListAsync();

    public async Task CreateCountryAsync(Country country)
    {
        await _unitOfWork.Countries.AddAsync(country);
        await _unitOfWork.SaveChangesAsync();
    }

    public async Task<bool> UpdateCountryAsync(int id, Country country)
    {
        var existing = await _unitOfWork.Countries.GetByIdAsync(id);
        if (existing == null)
        {
            return false;
        }

        existing.Name = country.Name;
        existing.NameBn = country.NameBn;
        existing.Nationality = country.Nationality;
        existing.Code = country.Code;
        existing.Order = country.Order;
        existing.IsDefault = country.IsDefault;
        existing.IsActive = country.IsActive;

        await _unitOfWork.Countries.UpdateAsync(existing);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> SoftDeleteCountryAsync(int id, string? deletedBy)
    {
        var country = await _unitOfWork.Countries.GetByIdAsync(id);
        if (country == null)
        {
            return false;
        }

        country.IsDeleted = true;
        country.DeletedAt = DateTime.UtcNow;
        country.DeletedBy = deletedBy;

        await _unitOfWork.Countries.UpdateAsync(country);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    // --- States ---

    public async Task<(IEnumerable<State> States, int TotalItems, int TotalPages)> GetStatesPagedAsync(int? countryId, string? search, int page, int pageSize = 10)
    {
        var query = _unitOfWork.States.Query().Include(s => s.Country).AsQueryable();

        if (countryId.HasValue)
        {
            query = query.Where(s => s.CountryId == countryId);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(s => s.Name.Contains(search));
        }

        var totalItems = await query.CountAsync();
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        var states = await query
            .OrderBy(s => s.Order)
            .ThenBy(s => s.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (states, totalItems, totalPages);
    }

    public async Task<State?> GetStateByIdAsync(int id) => await _unitOfWork.States.GetByIdAsync(id);

    public async Task<IEnumerable<State>> GetAllStatesAsync() =>
        await _unitOfWork.States.Query().OrderBy(s => s.Name).ToListAsync();

    public async Task CreateStateAsync(State state)
    {
        state.Slug = _slugService.Slugify(state.Name);
        await _unitOfWork.States.AddAsync(state);
        await _unitOfWork.SaveChangesAsync();
    }

    public async Task<bool> UpdateStateAsync(int id, State state)
    {
        var existing = await _unitOfWork.States.GetByIdAsync(id);
        if (existing == null)
        {
            return false;
        }

        existing.Name = state.Name;
        existing.NameBn = state.NameBn;
        existing.Abbreviation = state.Abbreviation;
        existing.CountryId = state.CountryId;
        existing.Slug = _slugService.Slugify(state.Name);
        existing.Order = state.Order;
        existing.IsDefault = state.IsDefault;
        existing.IsActive = state.IsActive;

        await _unitOfWork.States.UpdateAsync(existing);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> SoftDeleteStateAsync(int id, string? deletedBy)
    {
        var state = await _unitOfWork.States.GetByIdAsync(id);
        if (state == null)
        {
            return false;
        }

        state.IsDeleted = true;
        state.DeletedAt = DateTime.UtcNow;
        state.DeletedBy = deletedBy;

        await _unitOfWork.States.UpdateAsync(state);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    // --- Cities ---

    public async Task<(IEnumerable<City> Cities, int TotalItems, int TotalPages)> GetCitiesPagedAsync(int? stateId, int? countryId, string? search, int page, int pageSize = 10)
    {
        var query = _unitOfWork.Cities.Query().Include(c => c.State).Include(c => c.Country).AsQueryable();

        if (stateId.HasValue)
        {
            query = query.Where(c => c.StateId == stateId);
        }

        if (countryId.HasValue)
        {
            query = query.Where(c => c.CountryId == countryId);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(c => c.Name.Contains(search));
        }

        var totalItems = await query.CountAsync();
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        var cities = await query
            .OrderBy(c => c.Order)
            .ThenBy(c => c.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (cities, totalItems, totalPages);
    }

    public async Task<City?> GetCityByIdAsync(int id) => await _unitOfWork.Cities.GetByIdAsync(id);

    public async Task CreateCityAsync(City city)
    {
        city.Slug = _slugService.Slugify(city.Name);
        await _unitOfWork.Cities.AddAsync(city);
        await _unitOfWork.SaveChangesAsync();
    }

    public async Task<bool> UpdateCityAsync(int id, City city)
    {
        var existing = await _unitOfWork.Cities.GetByIdAsync(id);
        if (existing == null)
        {
            return false;
        }

        existing.Name = city.Name;
        existing.NameBn = city.NameBn;
        existing.StateId = city.StateId;
        existing.CountryId = city.CountryId;
        existing.ZipCode = city.ZipCode;
        existing.Slug = _slugService.Slugify(city.Name);
        existing.Order = city.Order;
        existing.IsDefault = city.IsDefault;
        existing.IsActive = city.IsActive;

        await _unitOfWork.Cities.UpdateAsync(existing);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> SoftDeleteCityAsync(int id, string? deletedBy)
    {
        var city = await _unitOfWork.Cities.GetByIdAsync(id);
        if (city == null)
        {
            return false;
        }

        city.IsDeleted = true;
        city.DeletedAt = DateTime.UtcNow;
        city.DeletedBy = deletedBy;

        await _unitOfWork.Cities.UpdateAsync(city);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    // --- Cascading lookups ---

    public async Task<IEnumerable<State>> GetActiveStatesByCountryAsync(int countryId) =>
        await _unitOfWork.States.Query()
            .Where(s => s.CountryId == countryId && s.IsActive)
            .OrderBy(s => s.Name)
            .ToListAsync();

    public async Task<IEnumerable<City>> GetActiveCitiesByStateAsync(int stateId) =>
        await _unitOfWork.Cities.Query()
            .Where(c => c.StateId == stateId && c.IsActive)
            .OrderBy(c => c.Name)
            .ToListAsync();
}
