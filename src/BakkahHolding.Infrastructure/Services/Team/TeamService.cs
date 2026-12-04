using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Team;

/// <summary>Team / Board: groups and members (admin CRUD, ordering, public read model).</summary>
public sealed class TeamService : ITeamService
{
    private readonly ApplicationDbContext _db;
    private readonly ISlugService _slugs;

    public TeamService(ApplicationDbContext db, ISlugService slugs)
    {
        _db = db;
        _slugs = slugs;
    }

    // ---------------------------------------------------------------- public

    public async Task<IReadOnlyList<TeamGroupWithMembers>> GetPublicTeamAsync(CancellationToken ct = default)
    {
        var groups = await _db.TeamGroups.AsNoTracking()
            .Where(g => g.IsActive)
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Id)
            .ToListAsync(ct);
        var ids = groups.Select(g => g.Id).ToList();
        var members = await _db.TeamMembers.AsNoTracking()
            .Where(m => m.IsActive && ids.Contains(m.TeamGroupId))
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Id)
            .ToListAsync(ct);

        return groups
            .Select(g => new TeamGroupWithMembers(g, members.Where(m => m.TeamGroupId == g.Id).ToList()))
            .Where(x => x.Members.Count > 0)
            .ToList();
    }

    public async Task<TeamMember?> GetPublicMemberBySlugAsync(string slug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        var s = slug.Trim().ToLowerInvariant();
        return await _db.TeamMembers.AsNoTracking()
            .Include(m => m.Group)
            .FirstOrDefaultAsync(m => m.Slug == s && m.IsActive && m.Group != null && m.Group.IsActive, ct);
    }

    // ---------------------------------------------------------------- groups

    public async Task<IReadOnlyList<TeamGroup>> GetGroupsAsync(CancellationToken ct = default) =>
        await _db.TeamGroups.AsNoTracking()
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Id)
            .ToListAsync(ct);

    public Task<TeamGroup?> GetGroupAsync(int id, CancellationToken ct = default) =>
        _db.TeamGroups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id, ct);

    public async Task<TeamGroup> SaveGroupAsync(TeamGroup group, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (string.IsNullOrWhiteSpace(group.NameEn))
            throw new ArgumentException("English name is required.", nameof(group));

        TeamGroup entity;
        if (group.Id == 0)
        {
            entity = new TeamGroup();
            _db.TeamGroups.Add(entity);
        }
        else
        {
            entity = await _db.TeamGroups.FirstOrDefaultAsync(g => g.Id == group.Id, ct)
                     ?? throw new KeyNotFoundException("Team group not found.");
            entity.UpdatedAt = DateTime.UtcNow;
        }

        entity.NameEn = group.NameEn.Trim();
        entity.NameBn = Clean(group.NameBn);
        entity.SortOrder = group.SortOrder;
        entity.IsActive = group.IsActive;

        var requested = string.IsNullOrWhiteSpace(group.Slug) ? entity.NameEn : group.Slug;
        if (group.Id == 0 || !string.Equals(entity.Slug, _slugs.Slugify(requested), StringComparison.Ordinal))
        {
            var id = entity.Id;
            entity.Slug = await _slugs.GenerateUniqueAsync(requested,
                c => _db.TeamGroups.IgnoreQueryFilters().AnyAsync(g => g.Slug == c && g.Id != id, ct),
                "group");
        }

        await _db.SaveChangesAsync(ct);
        return entity;
    }

    public async Task<bool> DeleteGroupAsync(int id, string? deletedBy, CancellationToken ct = default)
    {
        var group = await _db.TeamGroups.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (group == null) return false;
        // A group that still has members cannot be removed (members would silently disappear).
        if (await _db.TeamMembers.AnyAsync(m => m.TeamGroupId == id, ct)) return false;
        group.IsDeleted = true;
        group.DeletedAt = DateTime.UtcNow;
        group.DeletedBy = deletedBy;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ---------------------------------------------------------------- members

    public async Task<IReadOnlyList<TeamMember>> GetMembersAsync(int? groupId, CancellationToken ct = default)
    {
        var q = _db.TeamMembers.AsNoTracking().Include(m => m.Group).AsQueryable();
        if (groupId.HasValue) q = q.Where(m => m.TeamGroupId == groupId.Value);
        return await q.OrderBy(m => m.Group!.SortOrder).ThenBy(m => m.TeamGroupId)
            .ThenBy(m => m.SortOrder).ThenBy(m => m.Id)
            .ToListAsync(ct);
    }

    public Task<TeamMember?> GetMemberAsync(int id, CancellationToken ct = default) =>
        _db.TeamMembers.AsNoTracking().Include(m => m.Group).FirstOrDefaultAsync(m => m.Id == id, ct);

    public async Task<TeamMember> SaveMemberAsync(TeamMember member, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (string.IsNullOrWhiteSpace(member.NameEn))
            throw new ArgumentException("English name is required.", nameof(member));
        if (!await _db.TeamGroups.AnyAsync(g => g.Id == member.TeamGroupId, ct))
            throw new ArgumentException("Team group not found.", nameof(member));

        TeamMember entity;
        if (member.Id == 0)
        {
            entity = new TeamMember();
            _db.TeamMembers.Add(entity);
        }
        else
        {
            entity = await _db.TeamMembers.FirstOrDefaultAsync(m => m.Id == member.Id, ct)
                     ?? throw new KeyNotFoundException("Team member not found.");
            entity.UpdatedAt = DateTime.UtcNow;
        }

        entity.NameEn = member.NameEn.Trim();
        entity.NameBn = Clean(member.NameBn);
        entity.RoleEn = Clean(member.RoleEn);
        entity.RoleBn = Clean(member.RoleBn);
        entity.TeamGroupId = member.TeamGroupId;
        entity.SortOrder = member.SortOrder;
        entity.Photo = Clean(member.Photo);
        entity.BioParagraphsEn = Clean(member.BioParagraphsEn);
        entity.BioParagraphsBn = Clean(member.BioParagraphsBn);
        entity.BioBulletsEn = Clean(member.BioBulletsEn);
        entity.BioBulletsBn = Clean(member.BioBulletsBn);
        entity.LinkedIn = SafeUrl(member.LinkedIn);
        entity.Email = Clean(member.Email);
        entity.IsActive = member.IsActive;

        var requested = string.IsNullOrWhiteSpace(member.Slug) ? entity.NameEn : member.Slug;
        if (member.Id == 0 || !string.Equals(entity.Slug, _slugs.Slugify(requested), StringComparison.Ordinal))
        {
            var id = entity.Id;
            entity.Slug = await _slugs.GenerateUniqueAsync(requested,
                c => _db.TeamMembers.IgnoreQueryFilters().AnyAsync(m => m.Slug == c && m.Id != id, ct),
                "member");
        }

        await _db.SaveChangesAsync(ct);
        return entity;
    }

    public async Task DeleteMemberAsync(int id, string? deletedBy, CancellationToken ct = default)
    {
        var m = await _db.TeamMembers.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m == null) return;
        m.IsDeleted = true;
        m.DeletedAt = DateTime.UtcNow;
        m.DeletedBy = deletedBy;
        await _db.SaveChangesAsync(ct);
    }

    public async Task ReorderMembersAsync(int groupId, IReadOnlyList<int> orderedMemberIds, CancellationToken ct = default)
    {
        if (orderedMemberIds == null || orderedMemberIds.Count == 0) return;
        var members = await _db.TeamMembers.Where(m => m.TeamGroupId == groupId).ToListAsync(ct);
        var order = 0;
        foreach (var id in orderedMemberIds.Distinct())
        {
            var m = members.FirstOrDefault(x => x.Id == id);
            if (m == null) continue; // ids from another group are ignored
            order += 10;
            m.SortOrder = order;
            m.UpdatedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- helpers

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>Only absolute http(s) URLs are stored (blocks javascript: and data: links).</summary>
    private static string? SafeUrl(string? v)
    {
        var c = Clean(v);
        if (c == null) return null;
        return Uri.TryCreate(c, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            ? c
            : null;
    }
}
