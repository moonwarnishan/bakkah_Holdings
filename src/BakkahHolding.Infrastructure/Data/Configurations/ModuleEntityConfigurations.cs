using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Infrastructure.Data.Configurations;

// EF Core mapping for the foundation / module entities. Picked up by ApplyConfigurationsFromAssembly.
// Money is decimal(18,2). Every user id column is a FK to AspNetUsers with Restrict (no cascades on money).

internal static class ConfigExtensions
{
    public static void Money<T>(this EntityTypeBuilder<T> b, System.Linq.Expressions.Expression<Func<T, decimal>> p) where T : class
        => b.Property(p).HasPrecision(18, 2);

    public static void MoneyN<T>(this EntityTypeBuilder<T> b, System.Linq.Expressions.Expression<Func<T, decimal?>> p) where T : class
        => b.Property(p).HasPrecision(18, 2);
}

public class ServiceCategoryConfiguration : IEntityTypeConfiguration<ServiceCategory>
{
    public void Configure(EntityTypeBuilder<ServiceCategory> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => e.Slug).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.IsActive, e.SortOrder });
    }
}

public class ServiceItemConfiguration : IEntityTypeConfiguration<ServiceItem>
{
    public void Configure(EntityTypeBuilder<ServiceItem> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted && !e.Category!.IsDeleted);
        b.HasIndex(e => new { e.ServiceCategoryId, e.Slug }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.IsActive, e.IsFeatured, e.SortOrder });
        b.MoneyN(e => e.BasePrice);
        b.HasOne(e => e.Category).WithMany(c => c.Items).HasForeignKey(e => e.ServiceCategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ServiceRequestConfiguration : IEntityTypeConfiguration<ServiceRequest>
{
    public void Configure(EntityTypeBuilder<ServiceRequest> b)
    {
        b.HasIndex(e => e.ReferenceNo).IsUnique();
        b.HasIndex(e => e.UserId);
        b.HasIndex(e => e.AssignedProviderUserId);
        b.HasIndex(e => new { e.Status, e.CreatedAt });
        b.MoneyN(e => e.QuotedAmount);
        b.MoneyN(e => e.FinalAmount);
        b.HasOne(e => e.ServiceItem).WithMany().HasForeignKey(e => e.ServiceItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.AssignedProviderUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class TeamGroupConfiguration : IEntityTypeConfiguration<TeamGroup>
{
    public void Configure(EntityTypeBuilder<TeamGroup> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => e.Slug).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.IsActive, e.SortOrder });
    }
}

public class TeamMemberConfiguration : IEntityTypeConfiguration<TeamMember>
{
    public void Configure(EntityTypeBuilder<TeamMember> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted && !e.Group!.IsDeleted);
        b.HasIndex(e => e.Slug).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.TeamGroupId, e.IsActive, e.SortOrder });
        b.HasOne(e => e.Group).WithMany(g => g.Members).HasForeignKey(e => e.TeamGroupId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class MenuItemConfiguration : IEntityTypeConfiguration<MenuItem>
{
    public void Configure(EntityTypeBuilder<MenuItem> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => new { e.Location, e.ParentId, e.SortOrder });
        b.HasOne(e => e.Parent).WithMany(p => p.Children).HasForeignKey(e => e.ParentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.HasIndex(e => e.TranId).IsUnique();
        b.HasIndex(e => new { e.Status, e.CreatedAt });
        b.HasIndex(e => new { e.PurposeType, e.PurposeRefId });
        b.HasIndex(e => e.UserId);
        b.HasIndex(e => e.ValId).HasFilter("[ValId] IS NOT NULL");
        b.HasIndex(e => e.BankTranId).HasFilter("[BankTranId] IS NOT NULL");
        b.Money(e => e.Amount);
        b.MoneyN(e => e.StoreAmount);
        b.Property(e => e.Status).HasConversion<int>();
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PaymentLedgerEntryConfiguration : IEntityTypeConfiguration<PaymentLedgerEntry>
{
    public void Configure(EntityTypeBuilder<PaymentLedgerEntry> b)
    {
        b.HasKey(e => e.Id);
        b.Property(e => e.Amount).HasPrecision(18, 2);
        b.HasIndex(e => e.PaymentId);
        b.HasIndex(e => e.TranId);
        b.HasIndex(e => e.CreatedAt);
        // No FK to Payment on purpose: the ledger must survive anything that happens to payments.
    }
}

public class PaymentRefundConfiguration : IEntityTypeConfiguration<PaymentRefund>
{
    public void Configure(EntityTypeBuilder<PaymentRefund> b)
    {
        b.Money(e => e.Amount);
        b.HasIndex(e => e.PaymentId);
        b.HasOne(e => e.Payment).WithMany().HasForeignKey(e => e.PaymentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class BankTransferRecordConfiguration : IEntityTypeConfiguration<BankTransferRecord>
{
    public void Configure(EntityTypeBuilder<BankTransferRecord> b)
    {
        b.Money(e => e.Amount);
        b.HasIndex(e => new { e.Status, e.CreatedAt });
        b.HasIndex(e => e.UserId);
        b.HasIndex(e => e.PaymentId);
        b.HasOne(e => e.Payment).WithMany().HasForeignKey(e => e.PaymentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> b)
    {
        b.HasIndex(e => e.ReferenceNo).IsUnique();
        b.HasIndex(e => new { e.PropertyId, e.Status });
        b.HasIndex(e => new { e.UserId, e.CreatedAt });
        b.HasIndex(e => new { e.Status, e.ReservedUntil });
        b.Money(e => e.TotalPrice);
        b.Money(e => e.DepositAmount);
        b.Money(e => e.PaidAmount);
        b.Property(e => e.DepositPercent).HasPrecision(5, 2);
        b.Ignore(e => e.OutstandingAmount);
        b.HasOne(e => e.Property).WithMany().HasForeignKey(e => e.PropertyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.InstallmentPlan).WithMany().HasForeignKey(e => e.InstallmentPlanId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class InstallmentPlanConfiguration : IEntityTypeConfiguration<InstallmentPlan>
{
    public void Configure(EntityTypeBuilder<InstallmentPlan> b)
    {
        b.HasIndex(e => e.BookingId);
        b.Money(e => e.TotalAmount);
        b.Money(e => e.DownPayment);
        b.Money(e => e.FinancedAmount);
        b.Property(e => e.InterestPercent).HasPrecision(5, 2);
        b.HasOne(e => e.Booking).WithMany().HasForeignKey(e => e.BookingId).OnDelete(DeleteBehavior.NoAction);
    }
}

public class InstallmentConfiguration : IEntityTypeConfiguration<Installment>
{
    public void Configure(EntityTypeBuilder<Installment> b)
    {
        b.HasIndex(e => new { e.InstallmentPlanId, e.Number }).IsUnique();
        b.HasIndex(e => new { e.Status, e.DueDate });
        b.Money(e => e.Amount);
        b.Money(e => e.PaidAmount);
        b.Money(e => e.LateFee);
        b.Ignore(e => e.OutstandingAmount);
        b.HasOne(e => e.Plan).WithMany(p => p.Installments).HasForeignKey(e => e.InstallmentPlanId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LeaseConfiguration : IEntityTypeConfiguration<Lease>
{
    public void Configure(EntityTypeBuilder<Lease> b)
    {
        b.HasIndex(e => new { e.PropertyId, e.Status });
        b.HasIndex(e => new { e.TenantUserId, e.Status });
        b.Money(e => e.MonthlyRent);
        b.Money(e => e.SecurityDeposit);
        b.MoneyN(e => e.LateFeeFixedOverride);
        b.Property(e => e.LateFeePercentOverride).HasPrecision(5, 2);
        b.HasOne(e => e.Property).WithMany().HasForeignKey(e => e.PropertyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.TenantUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class RentInvoiceConfiguration : IEntityTypeConfiguration<RentInvoice>
{
    public void Configure(EntityTypeBuilder<RentInvoice> b)
    {
        b.HasIndex(e => e.InvoiceNo).IsUnique();
        // One invoice per lease per period: makes the monthly generator idempotent even under races.
        b.HasIndex(e => new { e.LeaseId, e.PeriodStart }).IsUnique();
        b.HasIndex(e => new { e.Status, e.DueDate });
        b.Money(e => e.Amount);
        b.Money(e => e.LateFee);
        b.Money(e => e.PaidAmount);
        b.Ignore(e => e.OutstandingAmount);
        b.HasOne(e => e.Lease).WithMany(l => l.Invoices).HasForeignKey(e => e.LeaseId).OnDelete(DeleteBehavior.Restrict);
    }
}
