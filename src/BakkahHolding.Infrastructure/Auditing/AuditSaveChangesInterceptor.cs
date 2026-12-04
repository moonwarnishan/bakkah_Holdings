using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Auditing;

/// <summary>
/// Records every insert / update / (soft) delete that goes through ApplicationDbContext as an
/// AuditLog row: who, when, which record, and old -> new values per field.
///
/// Changes are captured just before the save (while original values are still known) and written
/// right after it succeeds (so generated ids are known), in a second SaveChanges on the same
/// context - inside the caller's transaction when there is one. A failure to write the audit rows
/// is logged but never undoes or fails the user's own, already committed, change.
///
/// Also enforces that audit rows themselves can never be modified or deleted through EF.
/// Bulk ExecuteUpdate/ExecuteDelete statements bypass the change tracker and are not seen here.
/// </summary>
public sealed class AuditSaveChangesInterceptor : SaveChangesInterceptor
{
    private const int MaxValueLength = 4000;
    private const string Hidden = "(hidden)";

    // Bookkeeping columns whose changes would only add noise to the trail.
    private static readonly HashSet<string> IgnoredProperties = new(StringComparer.Ordinal)
    {
        "CreatedAt", "UpdatedAt", "DeletedAt", "DeletedBy",
        "ConcurrencyStamp", "SecurityStamp", "NormalizedEmail", "NormalizedUserName", "NormalizedName",
        "AccessFailedCount"
    };

    private static readonly Regex SecretName = new(
        "password|secret|token|apikey|api_key|privatekey|private_key|clientsecret",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex HtmlTag = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<AuditSaveChangesInterceptor> _logger;
    private readonly ConditionalWeakTable<DbContext, List<PendingChange>> _pending = new();
    private readonly ConditionalWeakTable<DbContext, AuditActor> _actors = new();

    public AuditSaveChangesInterceptor(ICurrentUserService currentUser, ILogger<AuditSaveChangesInterceptor> logger)
    {
        _currentUser = currentUser;
        _logger = logger;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        CaptureAsync(eventData.Context, async: false, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await CaptureAsync(eventData.Context, async: true, cancellationToken);
        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        WriteAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        await WriteAsync(eventData.Context, cancellationToken);
        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        if (eventData.Context != null) _pending.Remove(eventData.Context);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (eventData.Context != null) _pending.Remove(eventData.Context);
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------- capture

    private async Task CaptureAsync(DbContext? context, bool async, CancellationToken ct)
    {
        if (context == null) return;

        var pending = new List<PendingChange>();
        foreach (var entry in context.ChangeTracker.Entries().ToList())
        {
            if (entry.Entity is AuditLog)
            {
                if (entry.State is EntityState.Modified or EntityState.Deleted)
                {
                    throw new InvalidOperationException("Audit log entries are read-only and cannot be modified or deleted.");
                }
                continue;
            }

            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;

            var change = await DescribeAsync(entry, async, ct);
            if (change != null) pending.Add(change);
        }

        if (pending.Count > 0)
        {
            _pending.AddOrUpdate(context, pending);
        }
    }

    private static async Task<PendingChange?> DescribeAsync(EntityEntry entry, bool async, CancellationToken ct)
    {
        var change = new PendingChange
        {
            Entry = entry,
            EntityType = FriendlyTypeName(entry.Metadata.ClrType),
            Label = GetLabel(entry)
        };

        switch (entry.State)
        {
            case EntityState.Added:
                change.Action = AuditActions.Created;
                foreach (var prop in entry.Properties)
                {
                    if (IgnoredProperties.Contains(prop.Metadata.Name) || prop.Metadata.IsPrimaryKey()) continue;
                    var value = prop.CurrentValue;
                    if (value == null || value is string { Length: 0 } || prop.Metadata.Name == "IsDeleted") continue;
                    change.Changes[prop.Metadata.Name] = new() { ["New"] = Format(entry, prop, value) };
                }
                break;

            case EntityState.Deleted:
                change.Action = AuditActions.Deleted;
                change.EntityId = KeyOf(entry, original: true);
                foreach (var prop in entry.Properties)
                {
                    if (IgnoredProperties.Contains(prop.Metadata.Name) || prop.Metadata.IsPrimaryKey()) continue;
                    var value = prop.OriginalValue;
                    if (value == null || value is string { Length: 0 }) continue;
                    change.Changes[prop.Metadata.Name] = new() { ["Old"] = Format(entry, prop, value) };
                }
                break;

            case EntityState.Modified:
                change.Action = AuditActions.Updated;
                change.EntityId = KeyOf(entry, original: false);

                // An entity attached with Update() has original == current for every column, which
                // would hide what really changed; compare against the database row in that case.
                PropertyValues? databaseValues = null;
                var modified = entry.Properties.Where(p => p.IsModified && !IgnoredProperties.Contains(p.Metadata.Name)).ToList();
                if (modified.Count > 0 && modified.All(p => Equals(p.OriginalValue, p.CurrentValue)))
                {
                    databaseValues = async ? await entry.GetDatabaseValuesAsync(ct) : entry.GetDatabaseValues();
                }

                foreach (var prop in modified)
                {
                    var oldValue = databaseValues != null ? databaseValues[prop.Metadata] : prop.OriginalValue;
                    var newValue = prop.CurrentValue;
                    if (Equals(oldValue, newValue)) continue;

                    if (prop.Metadata.Name == "IsDeleted" && newValue is bool deleted)
                    {
                        change.Action = deleted ? AuditActions.Deleted : AuditActions.Restored;
                        continue;
                    }

                    change.Changes[prop.Metadata.Name] = new()
                    {
                        ["Old"] = Format(entry, prop, oldValue),
                        ["New"] = Format(entry, prop, newValue)
                    };
                }

                if (change.Action == AuditActions.Updated && change.Changes.Count == 0) return null;
                break;
        }

        return change;
    }

    // ---------------------------------------------------------------- write

    private async Task WriteAsync(DbContext? context, CancellationToken ct)
    {
        if (context is not ApplicationDbContext db || !_pending.TryGetValue(context, out var pending)) return;
        _pending.Remove(context);

        var rows = new List<AuditLog>(pending.Count);
        try
        {
            if (!_actors.TryGetValue(context, out var actor))
            {
                actor = await AuditActorResolver.ResolveAsync(db, _currentUser, ct);
                _actors.AddOrUpdate(context, actor);
            }

            foreach (var change in pending)
            {
                change.EntityId ??= KeyOf(change.Entry, original: false);

                var row = AuditActorResolver.NewEntry(_currentUser, actor);
                row.Action = change.Action;
                row.EntityType = AuditActorResolver.Truncate(change.EntityType, 100)!;
                row.EntityId = AuditActorResolver.Truncate(change.EntityId, 100);
                row.Summary = AuditActorResolver.Truncate(await BuildSummaryAsync(db, change, ct), 2000)!;
                row.Changes = change.Changes.Count == 0 ? null : JsonSerializer.Serialize(change.Changes, JsonOptions);
                rows.Add(row);
            }

            db.Set<AuditLog>().AddRange(rows);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not write {Count} audit log entries ({Entities})",
                pending.Count, string.Join(", ", pending.Select(p => $"{p.Action} {p.EntityType} {p.EntityId}")));

            // Don't leave unsaved audit rows tracked - they would be retried by an unrelated save.
            foreach (var row in rows)
            {
                var entry = db.Entry(row);
                if (entry.State != EntityState.Detached) entry.State = EntityState.Detached;
            }
        }
    }

    private static async Task<string> BuildSummaryAsync(ApplicationDbContext db, PendingChange change, CancellationToken ct)
    {
        var entity = change.Entry.Entity;

        switch (entity)
        {
            case Message m when change.Action == AuditActions.Created:
                return $"{m.SenderName} sent a message to {m.ReceiverName} ({m.ReceiverEmail}) — \"{m.Subject}\": {Excerpt(m.Content)}";

            case ContactReply r when change.Action == AuditActions.Created:
                return r.IsIncoming
                    ? $"Email received from {r.FromName} <{r.FromEmail}> on contact message #{r.ContactId} — \"{r.Subject}\": {Excerpt(r.Message)}"
                    : $"{r.FromName} replied by email to {r.ToEmail} on contact message #{r.ContactId} — \"{r.Subject}\": {Excerpt(r.Message)}";

            case Contact c when change.Action == AuditActions.Created:
                return $"New contact message from {c.Name} <{c.Email}> — \"{c.Subject}\": {Excerpt(c.Message)}";

            case UserNotification n when change.Action == AuditActions.Created:
                return $"Sent notification \"{n.Title}\" to {await UserLabelAsync(db, n.UserId, ct)}: {Excerpt(n.Message)}";

            case IdentityUserRole<string> ur:
                var roleName = await db.Roles.AsNoTracking().Where(r => r.Id == ur.RoleId).Select(r => r.Name).FirstOrDefaultAsync(ct) ?? ur.RoleId;
                var userLabel = await UserLabelAsync(db, ur.UserId, ct);
                return change.Action == AuditActions.Created
                    ? $"Assigned role {roleName} to {userLabel}"
                    : $"Removed role {roleName} from {userLabel}";
        }

        var text = $"{change.Action} {change.EntityType}";
        if (!string.IsNullOrEmpty(change.EntityId)) text += $" #{change.EntityId}";
        if (!string.IsNullOrEmpty(change.Label)) text += $" \"{change.Label}\"";
        if (change.Action == AuditActions.Updated && change.Changes.Count > 0)
        {
            var fields = change.Changes.Keys.Take(8).ToList();
            text += " — changed " + string.Join(", ", fields) + (change.Changes.Count > fields.Count ? ", …" : "");
        }
        return text;
    }

    private static async Task<string> UserLabelAsync(ApplicationDbContext db, string userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.FirstName, u.LastName, u.Email })
            .FirstOrDefaultAsync(ct);
        if (user == null) return userId;
        var name = $"{user.FirstName} {user.LastName}".Trim();
        return string.IsNullOrEmpty(name) ? user.Email ?? userId : $"{name} ({user.Email})";
    }

    // ---------------------------------------------------------------- helpers

    private static string? KeyOf(EntityEntry entry, bool original)
    {
        var key = entry.Metadata.FindPrimaryKey();
        if (key == null) return null;

        var parts = key.Properties
            .Select(p => (Name: p.Name, Value: original ? entry.Property(p.Name).OriginalValue : entry.Property(p.Name).CurrentValue))
            .ToList();

        return parts.Count == 1
            ? parts[0].Value?.ToString()
            : string.Join(", ", parts.Select(p => $"{p.Name}={p.Value}"));
    }

    private static string? GetLabel(EntityEntry entry)
    {
        if (entry.Entity is ApplicationUser user)
        {
            var name = $"{user.FirstName} {user.LastName}".Trim();
            return string.IsNullOrEmpty(name) ? user.Email : $"{name} ({user.Email})";
        }

        foreach (var name in new[] { "Title", "Name", "Subject", "FullName", "Key", "Slug", "Email", "UserName", "Code" })
        {
            if (entry.Metadata.FindProperty(name) is not { ClrType: var clr } || clr != typeof(string)) continue;
            var prop = entry.Property(name);
            var value = (entry.State == EntityState.Deleted ? prop.OriginalValue : prop.CurrentValue) as string;
            if (!string.IsNullOrWhiteSpace(value)) return AuditActorResolver.Truncate(value.Trim(), 150);
        }

        return null;
    }

    private static object? Format(EntityEntry entry, PropertyEntry prop, object? value)
    {
        if (value == null) return null;
        if (IsSecret(entry, prop)) return Hidden;

        return value switch
        {
            string s => s.Length > MaxValueLength ? s[..MaxValueLength] + $"… ({s.Length} characters)" : s,
            byte[] bytes => $"(binary, {bytes.Length} bytes)",
            Enum e => e.ToString(),
            DateTime or DateTimeOffset or TimeSpan or Guid or bool or decimal or double or float
                or int or long or short or byte => value,
            _ => value.ToString()
        };
    }

    private static bool IsSecret(EntityEntry entry, PropertyEntry prop)
    {
        var name = prop.Metadata.Name;
        if (name == "PasswordHash" || SecretName.IsMatch(name)) return true;

        // Identity tokens (password reset, authenticator keys, ...)
        if (entry.Entity is IdentityUserToken<string> && name == "Value") return true;

        // Settings rows such as "SmtpPassword" store the secret in a generic Value column.
        if (entry.Entity is Setting && name == "Value")
        {
            var key = entry.Property(nameof(Setting.Key)).CurrentValue as string;
            return key != null && SecretName.IsMatch(key);
        }

        return false;
    }

    private static string FriendlyTypeName(Type type)
    {
        var name = type.Name;
        var tick = name.IndexOf('`');
        if (tick > 0) name = name[..tick];

        return name switch
        {
            "ApplicationUser" => "User",
            "IdentityUserRole" => "UserRole",
            "IdentityRole" => "Role",
            "IdentityUserClaim" => "UserClaim",
            "IdentityUserLogin" => "UserLogin",
            "IdentityUserToken" => "UserToken",
            "IdentityRoleClaim" => "RoleClaim",
            _ => name
        };
    }

    private static string Excerpt(string? text, int max = 300)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var plain = Whitespace.Replace(HtmlTag.Replace(text, " "), " ").Trim();
        plain = System.Net.WebUtility.HtmlDecode(plain);
        return plain.Length <= max ? plain : plain[..max] + "…";
    }

    private sealed class PendingChange
    {
        public EntityEntry Entry { get; init; } = null!;
        public string Action { get; set; } = string.Empty;
        public string EntityType { get; init; } = string.Empty;
        public string? EntityId { get; set; }
        public string? Label { get; init; }
        public Dictionary<string, Dictionary<string, object?>> Changes { get; } = new();
    }
}
