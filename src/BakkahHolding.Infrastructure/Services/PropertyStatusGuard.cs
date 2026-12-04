using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.BookingInstallments;

namespace BakkahHolding.Infrastructure.Services;

public sealed class PropertyStatusGuard : IPropertyStatusGuard
{
    private readonly ApplicationDbContext _db;

    public PropertyStatusGuard(ApplicationDbContext db) => _db = db;

    public async Task<bool> IsStatusDrivenAsync(int propertyId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var booked = await _db.Bookings.AsNoTracking().AnyAsync(b =>
            b.PropertyId == propertyId && BookingRules.ActiveStatuses.Contains(b.Status)
            && !(b.Status == BookingStatus.Pending && b.ReservedUntil <= now), ct);
        if (booked) return true;
        return await _db.Leases.AsNoTracking().AnyAsync(l => l.PropertyId == propertyId && l.Status == LeaseStatus.Active, ct);
    }

    public async Task<bool> HasFinancialRecordsAsync(int propertyId, CancellationToken ct = default)
    {
        if (await IsStatusDrivenAsync(propertyId, ct)) return true;
        if (await _db.Leases.AsNoTracking().AnyAsync(l => l.PropertyId == propertyId && l.Status == LeaseStatus.Draft, ct)) return true;
        return await _db.InstallmentPlans.AsNoTracking().AnyAsync(p =>
            p.Booking != null && p.Booking.PropertyId == propertyId && p.Status == InstallmentPlanStatus.Active, ct);
    }
}
