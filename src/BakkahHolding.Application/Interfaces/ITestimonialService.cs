using Microsoft.AspNetCore.Http;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface ITestimonialService
{
    Task<IEnumerable<Testimonial>> GetAllTestimonialsAsync();
    Task<IEnumerable<Testimonial>> GetActiveTestimonialsAsync(int count = 5);

    // Admin: Testimonial CRUD
    Task<(IEnumerable<Testimonial> Testimonials, int TotalItems)> GetTestimonialsPagedAsync(int page, int pageSize);
    Task<Testimonial?> GetTestimonialByIdAsync(int id);
    Task<Testimonial> CreateTestimonialAsync(Testimonial testimonial, IFormFile? photo);
    Task<bool> UpdateTestimonialAsync(Testimonial testimonial, IFormFile? photo);
    Task<bool> DeleteTestimonialAsync(int id, string? deletedBy);
}
