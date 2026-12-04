using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Settings.Locations)]
public class LocationsController : Controller
{
    private readonly ILocationService _locationService;

    private const int PageSize = 10;

    public LocationsController(ILocationService locationService)
    {
        _locationService = locationService;
    }

    // Countries
    public async Task<IActionResult> Countries(string? search, int page = 1)
    {
        var (countries, totalItems, totalPages) = await _locationService.GetCountriesPagedAsync(search, page, PageSize);

        ViewBag.Search = search;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(countries);
    }

    public IActionResult CreateCountry()
    {
        return View(new Country());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCountry(Country country)
    {
        if (ModelState.IsValid)
        {
            await _locationService.CreateCountryAsync(country);

            TempData["Success"] = "flash.country.created.successfully";
            return RedirectToAction(nameof(Countries));
        }

        return View(country);
    }

    public async Task<IActionResult> EditCountry(int id)
    {
        var country = await _locationService.GetCountryByIdAsync(id);
        if (country == null)
        {
            TempData["Error"] = "flash.country.not.found";
            return RedirectToAction(nameof(Countries));
        }

        return View(country);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditCountry(int id, Country country)
    {
        if (id != country.Id)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var updated = await _locationService.UpdateCountryAsync(id, country);
            if (!updated)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.country.updated.successfully";
            return RedirectToAction(nameof(Countries));
        }

        return View(country);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCountry(int id)
    {
        var deleted = await _locationService.SoftDeleteCountryAsync(id, User.Identity?.Name);
        if (!deleted)
        {
            TempData["Error"] = "flash.country.not.found";
            return RedirectToAction(nameof(Countries));
        }

        TempData["Success"] = "flash.country.deleted.successfully";
        return RedirectToAction(nameof(Countries));
    }

    // States
    public async Task<IActionResult> States(int? countryId, string? search, int page = 1)
    {
        var (states, totalItems, totalPages) = await _locationService.GetStatesPagedAsync(countryId, search, page, PageSize);

        ViewBag.Countries = await _locationService.GetAllCountriesAsync();
        ViewBag.CountryId = countryId;
        ViewBag.Search = search;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(states);
    }

    public async Task<IActionResult> CreateState()
    {
        ViewBag.Countries = new SelectList(await _locationService.GetAllCountriesAsync(), "Id", "Name");
        return View(new State());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateState(State state)
    {
        if (ModelState.IsValid)
        {
            await _locationService.CreateStateAsync(state);

            TempData["Success"] = "flash.state.created.successfully";
            return RedirectToAction(nameof(States));
        }

        ViewBag.Countries = new SelectList(await _locationService.GetAllCountriesAsync(), "Id", "Name");
        return View(state);
    }

    public async Task<IActionResult> EditState(int id)
    {
        var state = await _locationService.GetStateByIdAsync(id);
        if (state == null)
        {
            TempData["Error"] = "flash.state.not.found";
            return RedirectToAction(nameof(States));
        }

        ViewBag.Countries = new SelectList(await _locationService.GetAllCountriesAsync(), "Id", "Name");
        return View(state);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditState(int id, State state)
    {
        if (id != state.Id)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var updated = await _locationService.UpdateStateAsync(id, state);
            if (!updated)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.state.updated.successfully";
            return RedirectToAction(nameof(States));
        }

        ViewBag.Countries = new SelectList(await _locationService.GetAllCountriesAsync(), "Id", "Name");
        return View(state);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteState(int id)
    {
        var deleted = await _locationService.SoftDeleteStateAsync(id, User.Identity?.Name);
        if (!deleted)
        {
            TempData["Error"] = "flash.state.not.found";
            return RedirectToAction(nameof(States));
        }

        TempData["Success"] = "flash.state.deleted.successfully";
        return RedirectToAction(nameof(States));
    }

    // Cities
    public async Task<IActionResult> Cities(int? stateId, int? countryId, string? search, int page = 1)
    {
        var (cities, totalItems, totalPages) = await _locationService.GetCitiesPagedAsync(stateId, countryId, search, page, PageSize);

        ViewBag.Countries = await _locationService.GetAllCountriesAsync();
        ViewBag.States = await _locationService.GetAllStatesAsync();
        ViewBag.CountryId = countryId;
        ViewBag.StateId = stateId;
        ViewBag.Search = search;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(cities);
    }

    public async Task<IActionResult> CreateCity()
    {
        ViewBag.Countries = new SelectList(await _locationService.GetAllCountriesAsync(), "Id", "Name");
        ViewBag.States = new SelectList(await _locationService.GetAllStatesAsync(), "Id", "Name");
        return View(new City());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCity(City city)
    {
        if (ModelState.IsValid)
        {
            await _locationService.CreateCityAsync(city);

            TempData["Success"] = "flash.city.created.successfully";
            return RedirectToAction(nameof(Cities));
        }

        ViewBag.Countries = new SelectList(await _locationService.GetAllCountriesAsync(), "Id", "Name");
        ViewBag.States = new SelectList(await _locationService.GetAllStatesAsync(), "Id", "Name");
        return View(city);
    }

    public async Task<IActionResult> EditCity(int id)
    {
        var city = await _locationService.GetCityByIdAsync(id);
        if (city == null)
        {
            TempData["Error"] = "flash.city.not.found";
            return RedirectToAction(nameof(Cities));
        }

        ViewBag.Countries = new SelectList(await _locationService.GetAllCountriesAsync(), "Id", "Name");
        ViewBag.States = new SelectList(await _locationService.GetAllStatesAsync(), "Id", "Name");
        return View(city);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditCity(int id, City city)
    {
        if (id != city.Id)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var updated = await _locationService.UpdateCityAsync(id, city);
            if (!updated)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.city.updated.successfully";
            return RedirectToAction(nameof(Cities));
        }

        ViewBag.Countries = new SelectList(await _locationService.GetAllCountriesAsync(), "Id", "Name");
        ViewBag.States = new SelectList(await _locationService.GetAllStatesAsync(), "Id", "Name");
        return View(city);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCity(int id)
    {
        var deleted = await _locationService.SoftDeleteCityAsync(id, User.Identity?.Name);
        if (!deleted)
        {
            TempData["Error"] = "flash.city.not.found";
            return RedirectToAction(nameof(Cities));
        }

        TempData["Success"] = "flash.city.deleted.successfully";
        return RedirectToAction(nameof(Cities));
    }

    // API for cascading dropdowns
    [HttpGet]
    public async Task<IActionResult> GetStatesByCountry(int countryId)
    {
        var states = await _locationService.GetActiveStatesByCountryAsync(countryId);
        return Json(states.Select(s => new { s.Id, s.Name }));
    }

    [HttpGet]
    public async Task<IActionResult> GetCitiesByState(int stateId)
    {
        var cities = await _locationService.GetActiveCitiesByStateAsync(stateId);
        return Json(cities.Select(c => new { c.Id, c.Name }));
    }

    [HasPermission(Permissions.Settings.Locations)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleCountryStatus(int id)
    {
        var e = await _locationService.GetCountryByIdAsync(id);
        if (e == null)
        {
            TempData["Error"] = "flash.not.found";
            return RedirectToAction(nameof(Countries));
        }

        e.IsActive = !e.IsActive;
        if (!await _locationService.UpdateCountryAsync(id, e))
        {
            TempData["Error"] = "flash.not.found";
        }
        else
        {
            TempData["Success"] = "flash.status.updated.successfully";
        }
        return RedirectToAction(nameof(Countries));
    }

    [HasPermission(Permissions.Settings.Locations)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStateStatus(int id)
    {
        var e = await _locationService.GetStateByIdAsync(id);
        if (e == null)
        {
            TempData["Error"] = "flash.not.found";
            return RedirectToAction(nameof(States));
        }

        e.IsActive = !e.IsActive;
        if (!await _locationService.UpdateStateAsync(id, e))
        {
            TempData["Error"] = "flash.not.found";
        }
        else
        {
            TempData["Success"] = "flash.status.updated.successfully";
        }
        return RedirectToAction(nameof(States));
    }

    [HasPermission(Permissions.Settings.Locations)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleCityStatus(int id)
    {
        var e = await _locationService.GetCityByIdAsync(id);
        if (e == null)
        {
            TempData["Error"] = "flash.not.found";
            return RedirectToAction(nameof(Cities));
        }

        e.IsActive = !e.IsActive;
        if (!await _locationService.UpdateCityAsync(id, e))
        {
            TempData["Error"] = "flash.not.found";
        }
        else
        {
            TempData["Success"] = "flash.status.updated.successfully";
        }
        return RedirectToAction(nameof(Cities));
    }
}
