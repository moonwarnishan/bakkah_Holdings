using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.ServiceMarketplace;

/// <summary>
/// M6: service request lifecycle.
/// New -> Quoted (admin quote or fixed price) -> Confirmed (customer confirms / pays) -> Assigned (admin picks a provider)
/// -> InProgress -> Completed (provider). Cancelled / Rejected end the flow.
/// Every customer or provider read/write is ownership checked inside this service (no IDOR).
/// </summary>
public sealed class ServiceRequestService : IServiceRequestService
{
    private static readonly Regex PhoneRegex = new(@"^[0-9+\-\s()]{6,30}$", RegexOptions.Compiled);
    private const int MaxOpenBurst = 5;

    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IPaymentService _payments;
    private readonly ILocalizer _l;
    private readonly ServiceRequestNotifier _notifier;

    public ServiceRequestService(
        ApplicationDbContext db, UserManager<ApplicationUser> users, IPaymentService payments,
        ILocalizer localizer, ServiceRequestNotifier notifier)
    {
        _db = db;
        _users = users;
        _payments = payments;
        _l = localizer;
        _notifier = notifier;
    }

    // Query helper: includes the item even when it was soft-deleted after the request was made.
    private IQueryable<ServiceRequest> Requests()
        => _db.ServiceRequests.IgnoreQueryFilters()
            .Include(r => r.ServiceItem).ThenInclude(i => i!.Category);

    private ServiceRequestResult Fail(string key, params object?[] args) => ServiceRequestResult.Fail(_l.Get(key, args));

    // ------------------------------------------------------------------ submit

    public async Task<ServiceRequestResult> SubmitAsync(SubmitServiceRequest request, CancellationToken ct = default)
    {
        if (request == null) return Fail("services.err.invalid");
        var name = (request.ContactName ?? "").Trim();
        var phone = (request.ContactPhone ?? "").Trim();
        var email = string.IsNullOrWhiteSpace(request.ContactEmail) ? null : request.ContactEmail.Trim();
        var address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();

        if (name.Length is < 2 or > 200) return Fail("services.err.name");
        if (!PhoneRegex.IsMatch(phone)) return Fail("services.err.phone");
        if (email != null && (email.Length > 200 || !IsValidEmail(email))) return Fail("services.err.email");
        if (address == null || address.Length < 5 || address.Length > 500) return Fail("services.err.address");
        if (notes is { Length: > 2000 }) return Fail("services.err.notes");
        if (request.PreferredDate.HasValue)
        {
            var d = request.PreferredDate.Value.Date;
            if (d < DateTime.Today.AddDays(-1) || d > DateTime.Today.AddYears(1)) return Fail("services.err.date");
        }

        if (string.IsNullOrWhiteSpace(request.UserId) || !await _db.Users.AnyAsync(u => u.Id == request.UserId, ct))
            return Fail("services.err.user");

        var item = await _db.ServiceItems.Include(i => i.Category)
            .FirstOrDefaultAsync(i => i.Id == request.ServiceItemId && i.IsActive && i.Category!.IsActive, ct);
        if (item == null) return Fail("services.err.itemUnavailable");

        int? propertyId = null;
        if (request.PropertyId.HasValue)
        {
            if (!await _db.Properties.AnyAsync(p => p.Id == request.PropertyId.Value, ct)) return Fail("services.err.property");
            propertyId = request.PropertyId;
        }

        var since = DateTime.UtcNow.AddMinutes(-10);
        var recent = await _db.ServiceRequests.CountAsync(r => r.UserId == request.UserId && r.CreatedAt >= since, ct);
        if (recent >= MaxOpenBurst) return Fail("services.err.tooMany");

        var entity = new ServiceRequest
        {
            ReferenceNo = await NewReferenceAsync(ct),
            ServiceItemId = item.Id,
            UserId = request.UserId,
            ContactName = name,
            ContactPhone = phone,
            ContactEmail = email,
            Address = address,
            PropertyId = propertyId,
            PreferredDate = request.PreferredDate,
            Notes = notes,
            Currency = item.Currency,
            Status = ServiceRequestStatus.New
        };

        // Fixed price with online payment: the amount is set by the server from the catalog, never by the client.
        if (item.RequirePaymentOnRequest && item.BasePrice is > 0)
        {
            entity.QuotedAmount = item.BasePrice;
            entity.Status = ServiceRequestStatus.Quoted;
        }

        _db.ServiceRequests.Add(entity);
        await _db.SaveChangesAsync(ct);

        entity.ServiceItem = item;
        await _notifier.NotifyCustomerAsync(entity, "services.notify.received", NotificationType.Success, ct);
        await _notifier.NotifyOfficeNewRequestAsync(entity, item.NameEn, ct);
        return new ServiceRequestResult(true, entity, null);
    }

    // ------------------------------------------------------------------ reads

    public async Task<IReadOnlyList<ServiceRequest>> ListForUserAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return Array.Empty<ServiceRequest>();
        return await Requests().AsNoTracking()
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.CreatedAt)
            .Take(500)
            .ToListAsync(ct);
    }

    public Task<ServiceRequest?> GetForUserAsync(int id, string userId, CancellationToken ct = default)
        => string.IsNullOrWhiteSpace(userId)
            ? Task.FromResult<ServiceRequest?>(null)
            : Requests().AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId, ct);

    public Task<ServiceRequest?> GetAsync(int id, CancellationToken ct = default)
        => Requests().AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<PagedList<ServiceRequest>> SearchAsync(ServiceRequestSearch search, CancellationToken ct = default)
    {
        search ??= new ServiceRequestSearch();
        var page = Math.Max(1, search.Page);
        var size = Math.Clamp(search.PageSize, 1, 100);
        var q = Requests().AsNoTracking();
        if (search.Status.HasValue) q = q.Where(r => r.Status == search.Status.Value);
        if (search.CategoryId.HasValue) q = q.Where(r => r.ServiceItem!.ServiceCategoryId == search.CategoryId.Value);
        if (!string.IsNullOrWhiteSpace(search.ProviderUserId)) q = q.Where(r => r.AssignedProviderUserId == search.ProviderUserId);
        if (!string.IsNullOrWhiteSpace(search.UserId)) q = q.Where(r => r.UserId == search.UserId);
        if (!string.IsNullOrWhiteSpace(search.Query))
        {
            var t = search.Query.Trim();
            q = q.Where(r => r.ReferenceNo.Contains(t) || r.ContactName.Contains(t) || r.ContactPhone.Contains(t));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(r => r.CreatedAt).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedList<ServiceRequest>(items, page, size, total);
    }

    // ------------------------------------------------------------------ admin transitions

    public async Task<ServiceRequestResult> QuoteAsync(int id, decimal amount, string adminUserId, CancellationToken ct = default)
    {
        if (amount <= 0 || amount > ServiceCatalogService.MaxPrice) return Fail("services.err.amount");
        var r = await Requests().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return Fail("services.err.notFound");
        if (r.IsPaid) return Fail("services.err.alreadyPaid");
        if (r.Status is not (ServiceRequestStatus.New or ServiceRequestStatus.Quoted)) return Fail("services.err.badState");

        // Re-quoting while a gateway session or transfer for the old amount is open would leave the money unmatched.
        if (await _db.Payments.AsNoTracking().AnyAsync(p => p.PurposeType == PaymentPurposeType.Service && p.PurposeRefId == r.Id
                && (p.Status == PaymentStatus.Pending || p.Status == PaymentStatus.Review), ct))
            return Fail("services.err.paymentPending");

        r.QuotedAmount = decimal.Round(amount, 2);
        r.Status = ServiceRequestStatus.Quoted;
        await _db.SaveChangesAsync(ct);
        await _notifier.NotifyCustomerStatusAsync(r, ct);
        return new ServiceRequestResult(true, r, null);
    }

    public async Task<ServiceRequestResult> ConfirmAsync(int id, string actorUserId, bool isAdmin, CancellationToken ct = default)
    {
        var r = await Requests().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null || (!isAdmin && r.UserId != actorUserId)) return Fail("services.err.notFound");

        if (isAdmin)
        {
            if (r.Status is not (ServiceRequestStatus.New or ServiceRequestStatus.Quoted)) return Fail("services.err.badState");
        }
        else
        {
            if (r.Status != ServiceRequestStatus.Quoted) return Fail("services.err.badState");
            // Fixed-price services that require online payment are confirmed by the payment itself.
            if (r.ServiceItem?.RequirePaymentOnRequest == true && !r.IsPaid) return Fail("services.err.paymentRequired");
        }

        r.Status = ServiceRequestStatus.Confirmed;
        await _db.SaveChangesAsync(ct);
        await _notifier.NotifyCustomerStatusAsync(r, ct);
        return new ServiceRequestResult(true, r, null);
    }

    public async Task<ServiceRequestResult> CancelAsync(int id, string actorUserId, bool isAdmin, string? reason, CancellationToken ct = default)
    {
        var r = await Requests().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null || (!isAdmin && r.UserId != actorUserId)) return Fail("services.err.notFound");

        var allowed = isAdmin
            ? r.Status is ServiceRequestStatus.New or ServiceRequestStatus.Quoted or ServiceRequestStatus.Confirmed
                or ServiceRequestStatus.Assigned or ServiceRequestStatus.InProgress
            : r.Status is ServiceRequestStatus.New or ServiceRequestStatus.Quoted or ServiceRequestStatus.Confirmed
                or ServiceRequestStatus.Assigned;
        if (!allowed) return Fail("services.err.badState");

        var previousProvider = r.AssignedProviderUserId;
        r.Status = ServiceRequestStatus.Cancelled;
        if (!string.IsNullOrWhiteSpace(reason))
            r.AdminNotes = Append(r.AdminNotes, _l[isAdmin ? "services.note.cancelledByAdmin" : "services.note.cancelledByCustomer"] + " " + reason.Trim());
        await _db.SaveChangesAsync(ct);

        await _notifier.NotifyCustomerStatusAsync(r, ct);
        if (!string.IsNullOrEmpty(previousProvider))
            await _notifier.NotifyProviderAsync(r, previousProvider, "services.notify.providerCancelled", ct);
        return new ServiceRequestResult(true, r, null);
    }

    public async Task<ServiceRequestResult> RejectAsync(int id, string adminUserId, string? reason, CancellationToken ct = default)
    {
        var r = await Requests().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return Fail("services.err.notFound");
        if (r.IsPaid) return Fail("services.err.alreadyPaid");
        if (r.Status is not (ServiceRequestStatus.New or ServiceRequestStatus.Quoted)) return Fail("services.err.badState");

        r.Status = ServiceRequestStatus.Rejected;
        if (!string.IsNullOrWhiteSpace(reason)) r.AdminNotes = Append(r.AdminNotes, _l["services.note.rejected"] + " " + reason.Trim());
        await _db.SaveChangesAsync(ct);
        await _notifier.NotifyCustomerStatusAsync(r, ct);
        return new ServiceRequestResult(true, r, null);
    }

    public async Task<ServiceRequestResult> AssignAsync(int id, string providerUserId, string adminUserId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(providerUserId)) return Fail("services.err.provider");
        var r = await Requests().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return Fail("services.err.notFound");
        if (r.Status is not (ServiceRequestStatus.New or ServiceRequestStatus.Confirmed or ServiceRequestStatus.Assigned))
            return Fail("services.err.badState");

        var provider = await _users.FindByIdAsync(providerUserId);
        if (provider == null || !await _users.IsInRoleAsync(provider, RoleNames.ServiceProvider)) return Fail("services.err.provider");
        if (provider.LockoutEnd.HasValue && provider.LockoutEnd.Value > DateTimeOffset.UtcNow) return Fail("services.err.provider");
        // A deactivated account cannot sign in, so the job would never be seen; the customer cannot serve their own request.
        if (!provider.IsActive) return Fail("services.err.provider");
        if (string.Equals(provider.Id, r.UserId, StringComparison.Ordinal)) return Fail("services.err.providerIsCustomer");

        var previous = r.AssignedProviderUserId;
        r.AssignedProviderUserId = provider.Id;
        r.AssignedAt = DateTime.UtcNow;
        r.Status = ServiceRequestStatus.Assigned;
        await _db.SaveChangesAsync(ct);

        await _notifier.NotifyProviderAsync(r, provider.Id, "services.notify.providerAssigned", ct);
        if (!string.IsNullOrEmpty(previous) && previous != provider.Id)
            await _notifier.NotifyProviderAsync(r, previous, "services.notify.providerUnassigned", ct);
        await _notifier.NotifyCustomerStatusAsync(r, ct);
        return new ServiceRequestResult(true, r, null);
    }

    public async Task<IReadOnlyList<ServiceProviderOption>> GetProviderOptionsAsync(CancellationToken ct = default)
    {
        var members = await _users.GetUsersInRoleAsync(RoleNames.ServiceProvider);
        var now = DateTimeOffset.UtcNow;
        var ids = members.Where(u => u.IsActive && (!u.LockoutEnd.HasValue || u.LockoutEnd.Value <= now)).Select(u => u.Id).ToList();
        var open = await _db.ServiceRequests.AsNoTracking()
            .Where(r => r.AssignedProviderUserId != null && ids.Contains(r.AssignedProviderUserId)
                        && (r.Status == ServiceRequestStatus.Assigned || r.Status == ServiceRequestStatus.InProgress))
            .GroupBy(r => r.AssignedProviderUserId!)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var counts = open.ToDictionary(x => x.UserId, x => x.Count);

        return members
            .Where(u => ids.Contains(u.Id))
            .Select(u => new ServiceProviderOption(
                u.Id, DisplayName(u), u.Email, counts.TryGetValue(u.Id, out var c) ? c : 0))
            .OrderBy(o => o.DisplayName)
            .ToList();
    }

    // ------------------------------------------------------------------ provider

    public async Task<PagedList<ServiceRequest>> ListForProviderAsync(
        string providerUserId, ServiceRequestStatus? status, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        if (string.IsNullOrWhiteSpace(providerUserId)) return PagedList<ServiceRequest>.Empty(page, pageSize);

        var q = Requests().AsNoTracking().Where(r => r.AssignedProviderUserId == providerUserId);
        if (status.HasValue) q = q.Where(r => r.Status == status.Value);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(r => r.AssignedAt ?? r.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedList<ServiceRequest>(items, page, pageSize, total);
    }

    public async Task<ServiceRequestResult> UpdateByProviderAsync(
        int id, string providerUserId, ServiceRequestStatus newStatus, string? notes, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(providerUserId)) return Fail("services.err.notFound");
        // Ownership: a request not assigned to this provider is reported as "not found".
        var r = await Requests().FirstOrDefaultAsync(x => x.Id == id && x.AssignedProviderUserId == providerUserId, ct);
        if (r == null) return Fail("services.err.notFound");

        var ok = newStatus switch
        {
            ServiceRequestStatus.InProgress => r.Status == ServiceRequestStatus.Assigned,
            ServiceRequestStatus.Completed => r.Status is ServiceRequestStatus.Assigned or ServiceRequestStatus.InProgress,
            _ => false
        };
        if (!ok) return Fail("services.err.badState");

        r.Status = newStatus;
        if (newStatus == ServiceRequestStatus.Completed) r.CompletedAt = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(notes)) r.ProviderNotes = Append(r.ProviderNotes, notes.Trim());
        await _db.SaveChangesAsync(ct);
        await _notifier.NotifyCustomerStatusAsync(r, ct);
        return new ServiceRequestResult(true, r, null);
    }

    // ------------------------------------------------------------------ payment

    public async Task<PaymentSessionResult> StartPaymentAsync(int id, string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return PaymentSessionResult.Fail(_l["services.err.notFound"]);
        var r = await Requests().FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
        if (r == null) return PaymentSessionResult.Fail(_l["services.err.notFound"]);
        if (r.IsPaid) return PaymentSessionResult.Fail(_l["services.err.alreadyPaid"]);
        if (r.Status is ServiceRequestStatus.Cancelled or ServiceRequestStatus.Rejected)
            return PaymentSessionResult.Fail(_l["services.err.badState"]);
        // The amount always comes from the server: the quote or the catalog fixed price.
        var amount = r.QuotedAmount;
        if (amount is null or <= 0) return PaymentSessionResult.Fail(_l["services.err.noAmount"]);

        var product = r.ServiceItem?.NameEn ?? r.ReferenceNo;
        var session = await _payments.CreateSessionAsync(new CreatePaymentRequest(
            PaymentPurposeType.Service, r.Id, decimal.Round(amount.Value, 2), r.Currency, userId,
            r.ContactName, r.ContactEmail, r.ContactPhone, product, "Service", r.Address), ct);

        if (session.Success && session.PaymentId > 0)
        {
            r.PaymentId = session.PaymentId;
            await _db.SaveChangesAsync(ct);
        }
        return session;
    }

    // ------------------------------------------------------------------ helpers

    private async Task<string> NewReferenceAsync(CancellationToken ct)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var chars = new char[6];
            for (var i = 0; i < chars.Length; i++) chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
            var reference = $"SR-{DateTime.UtcNow:yyMMdd}-{new string(chars)}";
            if (!await _db.ServiceRequests.AnyAsync(r => r.ReferenceNo == reference, ct)) return reference;
        }
        return $"SR-{Guid.NewGuid():N}"[..20].ToUpperInvariant();
    }

    private static bool IsValidEmail(string email)
    {
        try { return new MailAddress(email).Address == email; }
        catch (FormatException) { return false; }
    }

    private static string Append(string? existing, string addition)
    {
        var line = $"{DateTime.UtcNow:yyyy-MM-dd HH:mm} {addition}";
        var combined = string.IsNullOrEmpty(existing) ? line : existing + "\n" + line;
        // Keep the newest text when the column limit (2000) is reached.
        return combined.Length <= 2000 ? combined : combined[^2000..];
    }

    internal static string DisplayName(ApplicationUser u)
    {
        var full = $"{u.FirstName} {u.LastName}".Trim();
        return full.Length > 0 ? full : (u.Email ?? u.UserName ?? u.Id);
    }
}
