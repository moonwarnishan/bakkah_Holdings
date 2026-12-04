using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Web.Services.Ai;

public sealed record AiRunEntry(
    string? UserId, AiFeature Feature, AiProviderKind Provider, string? Model, int? LeadId,
    int InputTokens, int OutputTokens, decimal EstimatedCost, AiRunStatus Status, string? ErrorCode,
    int DurationMs, bool PiiMasked, string? PromptText, string? ResponseText);

public sealed class AiRunQuery
{
    public AiFeature? Feature { get; set; }
    public AiRunStatus? Status { get; set; }
    public AiProviderKind? Provider { get; set; }
    public string? UserText { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 30;
}

public sealed record AiRunPage(IReadOnlyList<AiRun> Items, int Total, int Page, int PageSize)
{
    public int TotalPages => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
}

/// <summary>Append-only audit of AI calls (AiRun). Never receives keys; prompt / response only when the entry carries them.</summary>
public interface IAiRunLog
{
    /// <summary>Writes the row; returns its id, or null when the audit write itself failed (never throws).</summary>
    Task<long?> WriteAsync(AiRunEntry entry, CancellationToken ct = default);

    Task<AiRunPage> SearchAsync(AiRunQuery query, CancellationToken ct = default);
}

public sealed class AiRunLog : IAiRunLog
{
    private const int MaxStoredChars = 20000;
    private readonly ApplicationDbContext _db;

    public AiRunLog(ApplicationDbContext db) => _db = db;

    public async Task<long?> WriteAsync(AiRunEntry e, CancellationToken ct = default)
    {
        AiRun? run = null;
        try
        {
            string? userName = null;
            if (!string.IsNullOrEmpty(e.UserId))
            {
                userName = await _db.Users.AsNoTracking().Where(u => u.Id == e.UserId)
                    .Select(u => (u.FirstName + " " + u.LastName).Trim()).FirstOrDefaultAsync(ct);
                if (string.IsNullOrWhiteSpace(userName)) userName = null;
            }
            run = new AiRun
            {
                UserId = e.UserId,
                UserName = Cut(userName, 200),
                Feature = e.Feature,
                Provider = e.Provider,
                Model = Cut(e.Model, 150),
                LeadId = e.LeadId,
                InputTokens = Math.Max(0, e.InputTokens),
                OutputTokens = Math.Max(0, e.OutputTokens),
                EstimatedCost = e.EstimatedCost,
                Status = e.Status,
                ErrorCode = Cut(e.ErrorCode, 100),
                DurationMs = Math.Max(0, e.DurationMs),
                PiiMasked = e.PiiMasked,
                PromptText = Cut(e.PromptText, MaxStoredChars),
                ResponseText = Cut(e.ResponseText, MaxStoredChars),
                CreatedAt = DateTime.UtcNow
            };
            _db.AiRuns.Add(run);
            await _db.SaveChangesAsync(ct);
            return run.Id;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            if (run != null) _db.Entry(run).State = EntityState.Detached;
            return null;
        }
    }

    public async Task<AiRunPage> SearchAsync(AiRunQuery q, CancellationToken ct = default)
    {
        var query = _db.AiRuns.AsNoTracking().AsQueryable();
        if (q.Feature.HasValue) query = query.Where(r => r.Feature == q.Feature.Value);
        if (q.Status.HasValue) query = query.Where(r => r.Status == q.Status.Value);
        if (q.Provider.HasValue) query = query.Where(r => r.Provider == q.Provider.Value);
        if (q.FromUtc.HasValue) query = query.Where(r => r.CreatedAt >= q.FromUtc.Value);
        if (q.ToUtc.HasValue) query = query.Where(r => r.CreatedAt < q.ToUtc.Value);
        if (!string.IsNullOrWhiteSpace(q.UserText))
        {
            var t = q.UserText.Trim();
            query = query.Where(r => r.UserName != null && r.UserName.Contains(t));
        }
        var size = Math.Clamp(q.PageSize, 5, 100);
        var page = Math.Max(1, q.Page);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(r => r.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new AiRunPage(items, total, page, size);
    }

    private static string? Cut(string? s, int max) => s == null ? null : s.Length <= max ? s : s[..max];
}

/// <summary>Per-user sliding window for the AI endpoints (default 20 calls per minute) so one account cannot burn the monthly caps.</summary>
public sealed class AiUserThrottle
{
    private readonly ConcurrentDictionary<string, Queue<DateTime>> _hits = new();
    private readonly int _limit;
    private readonly TimeSpan _window;

    public AiUserThrottle(int limit = 20, int windowSeconds = 60)
    {
        _limit = Math.Max(1, limit);
        _window = TimeSpan.FromSeconds(Math.Max(1, windowSeconds));
    }

    public bool TryAcquire(string userId, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var queue = _hits.GetOrAdd(userId, _ => new Queue<DateTime>());
        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() > _window) queue.Dequeue();
            if (queue.Count >= _limit) return false;
            queue.Enqueue(now);
            return true;
        }
    }
}
