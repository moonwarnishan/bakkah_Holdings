using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Common;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Menus;

/// <summary>
/// Header / footer menus (M3). Admin CRUD works on <see cref="MenuItem"/> rows; the public site renders
/// <see cref="GetMenuAsync"/>, a cached, language-resolved and permission-filtered tree. Two levels only
/// (top-level item or footer column, plus its children).
/// Validation failures throw <see cref="ArgumentException"/> whose Message is a localizer key ("settings.menus.err.*")
/// and whose ParamName is the form field.
/// </summary>
public sealed class MenuService : IMenuService
{
    private const string CachePrefix = "BakkahHolding:Menu:";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);

    private sealed record Row(int Id, int? ParentId, string LabelEn, string? LabelBn, string? Url, bool RequiresAuth,
        string? PermissionKey, bool OpenInNewTab, int SortOrder);

    private readonly ApplicationDbContext _db;
    private readonly IMemoryCache _cache;

    public MenuService(ApplicationDbContext db, IMemoryCache cache)
    {
        _db = db;
        _cache = cache;
    }

    public async Task<IReadOnlyList<MenuNode>> GetMenuAsync(
        MenuLocation location, string? lang, bool isAuthenticated, Func<string, bool> hasPermission, CancellationToken ct = default)
    {
        var rows = await GetRowsAsync(location, ct);

        bool Visible(Row r) =>
            (!r.RequiresAuth || isAuthenticated)
            && (string.IsNullOrWhiteSpace(r.PermissionKey) || (isAuthenticated && hasPermission(r.PermissionKey!)));

        MenuNode ToNode(Row r) => new()
        {
            Id = r.Id,
            Label = Bilingual.Pick(lang, r.LabelEn, r.LabelBn),
            Url = string.IsNullOrWhiteSpace(r.Url) ? null : r.Url,
            OpenInNewTab = r.OpenInNewTab
        };

        var result = new List<MenuNode>();
        foreach (var top in rows.Where(r => r.ParentId == null && Visible(r)))
        {
            var node = ToNode(top);
            foreach (var child in rows.Where(r => r.ParentId == top.Id && Visible(r)))
                node.Children.Add(ToNode(child));
            // A heading without a link and without visible children would render as an empty label.
            if (node.Url == null && node.Children.Count == 0) continue;
            result.Add(node);
        }
        return result;
    }

    public async Task<IReadOnlyList<MenuItem>> GetAllAsync(MenuLocation location, CancellationToken ct = default) =>
        await _db.MenuItems.AsNoTracking()
            .Where(m => m.Location == location)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Id)
            .ToListAsync(ct);

    public async Task<MenuItem?> GetAsync(int id, CancellationToken ct = default) =>
        await _db.MenuItems.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, ct);

    public async Task<MenuItem> SaveAsync(MenuItem item, CancellationToken ct = default)
    {
        var labelEn = (item.LabelEn ?? string.Empty).Trim();
        var labelBn = string.IsNullOrWhiteSpace(item.LabelBn) ? null : item.LabelBn.Trim();
        var url = string.IsNullOrWhiteSpace(item.Url) ? null : item.Url.Trim();
        var permission = string.IsNullOrWhiteSpace(item.PermissionKey) ? null : item.PermissionKey.Trim();

        if (labelEn.Length == 0) throw new ArgumentException("settings.menus.err.label", nameof(MenuItem.LabelEn));
        if (labelEn.Length > 200 || (labelBn?.Length ?? 0) > 200) throw new ArgumentException("settings.menus.err.labelLength", nameof(MenuItem.LabelEn));
        if (url != null && !IsSafeMenuUrl(url)) throw new ArgumentException("settings.menus.err.url", nameof(MenuItem.Url));
        if (permission != null && !Permissions.IsKnown(permission)) throw new ArgumentException("settings.menus.err.permission", nameof(MenuItem.PermissionKey));

        MenuItem? parent = null;
        if (item.ParentId.HasValue)
        {
            parent = await _db.MenuItems.FirstOrDefaultAsync(m => m.Id == item.ParentId.Value, ct);
            if (parent == null || parent.Location != item.Location || parent.ParentId != null || parent.Id == item.Id)
                throw new ArgumentException("settings.menus.err.parent", nameof(MenuItem.ParentId));
        }

        MenuItem entity;
        if (item.Id == 0)
        {
            entity = new MenuItem { Location = item.Location, ParentId = item.ParentId };
            entity.SortOrder = (await _db.MenuItems
                .Where(m => m.Location == item.Location && m.ParentId == item.ParentId)
                .Select(m => (int?)m.SortOrder).MaxAsync(ct) ?? 0) + 10;
            _db.MenuItems.Add(entity);
        }
        else
        {
            entity = await _db.MenuItems.FirstOrDefaultAsync(m => m.Id == item.Id, ct)
                     ?? throw new ArgumentException("settings.menus.err.notFound", nameof(MenuItem.Id));

            var movesToOtherGroup = entity.ParentId != item.ParentId || entity.Location != item.Location;
            if (movesToOtherGroup)
            {
                // An item that has children cannot become a child itself (two levels only), and its children
                // must follow it if the location changes.
                var hasChildren = await _db.MenuItems.AnyAsync(m => m.ParentId == entity.Id, ct);
                if (hasChildren && item.ParentId != null) throw new ArgumentException("settings.menus.err.depth", nameof(MenuItem.ParentId));
                if (hasChildren && entity.Location != item.Location)
                {
                    foreach (var child in await _db.MenuItems.Where(m => m.ParentId == entity.Id).ToListAsync(ct))
                        child.Location = item.Location;
                }
                entity.Location = item.Location;
                entity.ParentId = item.ParentId;
                entity.SortOrder = (await _db.MenuItems
                    .Where(m => m.Location == item.Location && m.ParentId == item.ParentId && m.Id != entity.Id)
                    .Select(m => (int?)m.SortOrder).MaxAsync(ct) ?? 0) + 10;
            }
            entity.UpdatedAt = DateTime.UtcNow;
        }

        entity.LabelEn = labelEn;
        entity.LabelBn = labelBn;
        entity.Url = url;
        entity.RequiresAuth = item.RequiresAuth;
        entity.PermissionKey = permission;
        entity.OpenInNewTab = item.OpenInNewTab;
        entity.IsActive = item.IsActive;

        await _db.SaveChangesAsync(ct);
        Invalidate();
        return entity;
    }

    public async Task DeleteAsync(int id, string? deletedBy, CancellationToken ct = default)
    {
        var item = await _db.MenuItems.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (item == null) return;

        var now = DateTime.UtcNow;
        foreach (var child in await _db.MenuItems.Where(m => m.ParentId == id).ToListAsync(ct))
        {
            child.IsDeleted = true;
            child.DeletedAt = now;
            child.DeletedBy = deletedBy;
        }
        item.IsDeleted = true;
        item.DeletedAt = now;
        item.DeletedBy = deletedBy;
        await _db.SaveChangesAsync(ct);
        Invalidate();
    }

    public async Task ReorderAsync(MenuLocation location, int? parentId, IReadOnlyList<int> orderedIds, CancellationToken ct = default)
    {
        var siblings = await _db.MenuItems
            .Where(m => m.Location == location && m.ParentId == parentId)
            .ToListAsync(ct);
        if (siblings.Count == 0) return;

        var position = 0;
        var seen = new HashSet<int>();
        foreach (var id in orderedIds)
        {
            var sibling = siblings.FirstOrDefault(s => s.Id == id);
            if (sibling == null || !seen.Add(id)) continue; // ignore ids that are not in this sibling group
            position += 10;
            if (sibling.SortOrder != position)
            {
                sibling.SortOrder = position;
                sibling.UpdatedAt = DateTime.UtcNow;
            }
        }
        // Siblings that were not listed keep their relative order after the listed ones.
        foreach (var rest in siblings.Where(s => !seen.Contains(s.Id)).OrderBy(s => s.SortOrder).ThenBy(s => s.Id))
        {
            position += 10;
            rest.SortOrder = position;
        }

        await _db.SaveChangesAsync(ct);
        Invalidate();
    }

    public void Invalidate()
    {
        foreach (var location in Enum.GetValues<MenuLocation>())
            _cache.Remove(CachePrefix + location);
    }

    /// <summary>Site-relative path, "#anchor", http(s), mailto: or tel: with no markup or whitespace characters.</summary>
    public static bool IsSafeMenuUrl(string url)
    {
        if (url.Length > 500 || url.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '"' or '\'' or '`' or '\\'))
            return false;
        if (url.StartsWith('/')) return !url.StartsWith("//", StringComparison.Ordinal);
        if (url.StartsWith('#')) return true;
        if (url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)) return url.Length > 5;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
               && !string.IsNullOrEmpty(uri.Host);
    }

    private async Task<IReadOnlyList<Row>> GetRowsAsync(MenuLocation location, CancellationToken ct)
    {
        var key = CachePrefix + location;
        if (_cache.TryGetValue(key, out IReadOnlyList<Row>? cached) && cached != null) return cached;

        var rows = await _db.MenuItems.AsNoTracking()
            .Where(m => m.Location == location && m.IsActive)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Id)
            .Select(m => new Row(m.Id, m.ParentId, m.LabelEn, m.LabelBn, m.Url, m.RequiresAuth, m.PermissionKey, m.OpenInNewTab, m.SortOrder))
            .ToListAsync(ct);

        // An inactive parent hides its children: drop rows whose parent is not in the active set.
        var ids = rows.Select(r => r.Id).ToHashSet();
        IReadOnlyList<Row> result = rows.Where(r => r.ParentId == null || ids.Contains(r.ParentId.Value)).ToList();
        _cache.Set(key, result, CacheDuration);
        return result;
    }
}
