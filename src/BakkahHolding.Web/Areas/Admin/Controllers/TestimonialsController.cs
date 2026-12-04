using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Testimonials.View)]
public class TestimonialsController : Controller
{
    private readonly ITestimonialService _testimonialService;

    public TestimonialsController(ITestimonialService testimonialService)
    {
        _testimonialService = testimonialService;
    }

    public async Task<IActionResult> Index(int page = 1)
    {
        const int pageSize = AppConstants.Pagination.DefaultPageSize;

        var (testimonials, totalItems) = await _testimonialService.GetTestimonialsPagedAsync(page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = totalPages;
        ViewBag.TotalItems = totalItems;

        return View(testimonials);
    }

    [HasPermission(Permissions.Testimonials.Manage)]
    public IActionResult Create()
    {
        return View(new Testimonial());
    }

    [HasPermission(Permissions.Testimonials.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Testimonial testimonial, IFormFile? photo)
    {
        if (ModelState.IsValid)
        {
            await _testimonialService.CreateTestimonialAsync(testimonial, photo);

            TempData["Success"] = "flash.testimonial.created.successfully";
            return RedirectToAction(nameof(Index));
        }

        return View(testimonial);
    }

    [HasPermission(Permissions.Testimonials.Manage)]
    public async Task<IActionResult> Edit(int id)
    {
        var testimonial = await _testimonialService.GetTestimonialByIdAsync(id);
        if (testimonial == null)
        {
            TempData["Error"] = "flash.testimonial.not.found";
            return RedirectToAction(nameof(Index));
        }

        return View(testimonial);
    }

    [HasPermission(Permissions.Testimonials.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Testimonial testimonial, IFormFile? photo)
    {
        if (id != testimonial.Id)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var success = await _testimonialService.UpdateTestimonialAsync(testimonial, photo);
            if (!success)
            {
                return NotFound();
            }

            TempData["Success"] = "flash.testimonial.updated.successfully";
            return RedirectToAction(nameof(Index));
        }

        return View(testimonial);
    }

    [HasPermission(Permissions.Testimonials.Manage)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var success = await _testimonialService.DeleteTestimonialAsync(id, User.Identity?.Name);
        if (!success)
        {
            TempData["Error"] = "flash.testimonial.not.found";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.testimonial.deleted.successfully";
        return RedirectToAction(nameof(Index));
    }
}
