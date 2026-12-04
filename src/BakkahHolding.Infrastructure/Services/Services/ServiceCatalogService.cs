using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.ServiceMarketplace;

/// <summary>M6: DB-driven services catalog (categories and items). Public reads only return active rows.</summary>
public sealed class ServiceCatalogService : IServiceCatalogService
{
    public const decimal MaxPrice = 100_000_000m;

    private readonly ApplicationDbContext _db;
    private readonly ISlugService _slugs;

    public ServiceCatalogService(ApplicationDbContext db, ISlugService slugs)
    {
        _db = db;
        _slugs = slugs;
    }

    // ------------------------------------------------------------------ public

    public async Task<IReadOnlyList<ServiceCategory>> GetActiveCategoriesAsync(CancellationToken ct = default)
        => await _db.ServiceCategories.AsNoTracking()
            .Where(c => c.IsActive)
            .Include(c => c.Items.Where(i => i.IsActive).OrderBy(i => i.SortOrder).ThenBy(i => i.NameEn))
            .OrderBy(c => c.SortOrder).ThenBy(c => c.NameEn)
            .ToListAsync(ct);

    public async Task<ServiceCategory?> GetCategoryBySlugAsync(string slug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        var key = slug.Trim().ToLowerInvariant();
        return await _db.ServiceCategories.AsNoTracking()
            .Where(c => c.IsActive && c.Slug == key)
            .Include(c => c.Items.Where(i => i.IsActive).OrderBy(i => i.SortOrder).ThenBy(i => i.NameEn))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<ServiceItem?> GetItemBySlugAsync(string categorySlug, string itemSlug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(categorySlug) || string.IsNullOrWhiteSpace(itemSlug)) return null;
        var c = categorySlug.Trim().ToLowerInvariant();
        var i = itemSlug.Trim().ToLowerInvariant();
        return await _db.ServiceItems.AsNoTracking()
            .Include(x => x.Category)
            .Where(x => x.IsActive && x.Slug == i && x.Category!.IsActive && x.Category.Slug == c)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<ServiceItem>> GetFeaturedItemsAsync(int take = 6, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, 48);
        return await _db.ServiceItems.AsNoTracking()
            .Include(x => x.Category)
            .Where(x => x.IsActive && x.IsFeatured && x.Category!.IsActive)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.NameEn)
            .Take(take)
            .ToListAsync(ct);
    }

    // ------------------------------------------------------------------ admin: categories

    public async Task<IReadOnlyList<ServiceCategory>> GetAllCategoriesAsync(CancellationToken ct = default)
        => await _db.ServiceCategories.AsNoTracking()
            .Include(c => c.Items)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.NameEn)
            .ToListAsync(ct);

    public Task<ServiceCategory?> GetCategoryAsync(int id, CancellationToken ct = default)
        => _db.ServiceCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);

    public async Task<ServiceCategory> SaveCategoryAsync(ServiceCategory category, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(category);
        if (string.IsNullOrWhiteSpace(category.NameEn))
            throw new ArgumentException("English name is required.", nameof(category));

        ServiceCategory target;
        if (category.Id == 0)
        {
            target = new ServiceCategory();
            _db.ServiceCategories.Add(target);
        }
        else
        {
            target = await _db.ServiceCategories.FirstOrDefaultAsync(c => c.Id == category.Id, ct)
                     ?? throw new KeyNotFoundException("Service category not found.");
        }

        var id = target.Id;
        var baseSlug = string.IsNullOrWhiteSpace(category.Slug) ? category.NameEn : category.Slug;
        target.Slug = await _slugs.GenerateUniqueAsync(baseSlug,
            async s => await _db.ServiceCategories.AnyAsync(c => c.Slug == s && c.Id != id, ct), "service");
        target.NameEn = category.NameEn.Trim();
        target.NameBn = Clean(category.NameBn);
        target.DescriptionEn = Clean(category.DescriptionEn);
        target.DescriptionBn = Clean(category.DescriptionBn);
        target.Icon = Clean(category.Icon);
        target.Image = Clean(category.Image);
        target.SortOrder = category.SortOrder;
        target.IsActive = category.IsActive;

        await _db.SaveChangesAsync(ct);
        return target;
    }

    public async Task DeleteCategoryAsync(int id, string? deletedBy, CancellationToken ct = default)
    {
        var cat = await _db.ServiceCategories.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (cat == null) return;
        var now = DateTime.UtcNow;
        cat.IsDeleted = true;
        cat.DeletedAt = now;
        cat.DeletedBy = deletedBy;
        // Items are hidden by their query filter once the category is deleted; mark them too for clarity.
        var items = await _db.ServiceItems.Where(i => i.ServiceCategoryId == id).ToListAsync(ct);
        foreach (var item in items)
        {
            item.IsDeleted = true;
            item.DeletedAt = now;
            item.DeletedBy = deletedBy;
        }
        await _db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------ admin: items

    public async Task<PagedList<ServiceItem>> SearchItemsAsync(int? categoryId, string? query, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var q = _db.ServiceItems.AsNoTracking().Include(i => i.Category).AsQueryable();
        if (categoryId.HasValue) q = q.Where(i => i.ServiceCategoryId == categoryId.Value);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            q = q.Where(i => i.NameEn.Contains(term) || (i.NameBn != null && i.NameBn.Contains(term)) || i.Slug.Contains(term));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(i => i.Category!.SortOrder).ThenBy(i => i.SortOrder).ThenBy(i => i.NameEn)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedList<ServiceItem>(items, page, pageSize, total);
    }

    public Task<ServiceItem?> GetItemAsync(int id, CancellationToken ct = default)
        => _db.ServiceItems.AsNoTracking().Include(i => i.Category).FirstOrDefaultAsync(i => i.Id == id, ct);

    public async Task<ServiceItem> SaveItemAsync(ServiceItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (string.IsNullOrWhiteSpace(item.NameEn))
            throw new ArgumentException("English name is required.", nameof(item));
        if (item.BasePrice is < 0 or > MaxPrice)
            throw new ArgumentException("Price is out of range.", nameof(item));
        if (!await _db.ServiceCategories.AnyAsync(c => c.Id == item.ServiceCategoryId, ct))
            throw new ArgumentException("Category not found.", nameof(item));

        ServiceItem target;
        if (item.Id == 0)
        {
            target = new ServiceItem();
            _db.ServiceItems.Add(target);
        }
        else
        {
            target = await _db.ServiceItems.FirstOrDefaultAsync(i => i.Id == item.Id, ct)
                     ?? throw new KeyNotFoundException("Service not found.");
        }

        var id = target.Id;
        var categoryId = item.ServiceCategoryId;
        var baseSlug = string.IsNullOrWhiteSpace(item.Slug) ? item.NameEn : item.Slug;
        target.ServiceCategoryId = categoryId;
        target.Slug = await _slugs.GenerateUniqueAsync(baseSlug,
            async s => await _db.ServiceItems.AnyAsync(i => i.Slug == s && i.ServiceCategoryId == categoryId && i.Id != id, ct), "service");
        target.NameEn = item.NameEn.Trim();
        target.NameBn = Clean(item.NameBn);
        target.SummaryEn = Clean(item.SummaryEn);
        target.SummaryBn = Clean(item.SummaryBn);
        target.DescriptionEn = Clean(item.DescriptionEn);
        target.DescriptionBn = Clean(item.DescriptionBn);
        target.Image = Clean(item.Image);
        target.BasePrice = item.BasePrice.HasValue ? decimal.Round(item.BasePrice.Value, 2) : null;
        target.PriceUnitEn = Clean(item.PriceUnitEn);
        target.PriceUnitBn = Clean(item.PriceUnitBn);
        var currency = (item.Currency ?? "").Trim().ToUpperInvariant();
        target.Currency = currency.Length == 3 ? currency : "BDT";
        // Online payment on request only makes sense with a price.
        target.RequirePaymentOnRequest = item.RequirePaymentOnRequest && target.BasePrice is > 0;
        target.DurationEn = Clean(item.DurationEn);
        target.DurationBn = Clean(item.DurationBn);
        target.SortOrder = item.SortOrder;
        target.IsActive = item.IsActive;
        target.IsFeatured = item.IsFeatured;

        await _db.SaveChangesAsync(ct);
        return target;
    }

    public async Task DeleteItemAsync(int id, string? deletedBy, CancellationToken ct = default)
    {
        var item = await _db.ServiceItems.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item == null) return;
        item.IsDeleted = true;
        item.DeletedAt = DateTime.UtcNow;
        item.DeletedBy = deletedBy;
        await _db.SaveChangesAsync(ct);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
