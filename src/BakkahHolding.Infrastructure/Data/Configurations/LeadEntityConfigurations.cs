using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Infrastructure.Data.Configurations;

// EF Core mapping for the Lead (CRM) + AI entities. Picked up by ApplyConfigurationsFromAssembly.
// Rules: user-id columns that matter are FKs to AspNetUsers with Restrict; money decimal(18,2); unique indexes on
// soft-deletable rows are filtered; the open-lead duplicate keys are filtered UNIQUE (race safety: a concurrent
// second insert fails with a unique violation and LeadService retries as a merge).

public class LeadConfiguration : IEntityTypeConfiguration<Lead>
{
    /// <summary>Predicate shared by both duplicate-key indexes: live, open, not merged away.</summary>
    internal const string OpenLiveFilter = "[IsDeleted] = 0 AND [IsClosed] = 0 AND [MergedIntoLeadId] IS NULL";

    public void Configure(EntityTypeBuilder<Lead> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);

        b.HasIndex(e => e.ReferenceNo).IsUnique();

        // Duplicate protection: at most ONE live open lead per normalized phone and per normalized email.
        b.HasIndex(e => e.NormalizedPhone, "UX_Leads_OpenPhone").IsUnique()
            .HasFilter("[NormalizedPhone] IS NOT NULL AND " + OpenLiveFilter);
        b.HasIndex(e => e.NormalizedEmail, "UX_Leads_OpenEmail").IsUnique()
            .HasFilter("[NormalizedEmail] IS NOT NULL AND " + OpenLiveFilter);
        // Lookup of closed leads by contact (reopen window / previous-lead link).
        b.HasIndex(e => e.NormalizedPhone, "IX_Leads_NormalizedPhone").HasFilter("[NormalizedPhone] IS NOT NULL");
        b.HasIndex(e => e.NormalizedEmail, "IX_Leads_NormalizedEmail").HasFilter("[NormalizedEmail] IS NOT NULL");

        // Idempotent legacy migration.
        b.HasIndex(e => e.LegacyConsultId, "UX_Leads_LegacyConsult").IsUnique().HasFilter("[LegacyConsultId] IS NOT NULL");
        b.HasIndex(e => e.LegacyContactId, "UX_Leads_LegacyContact").IsUnique().HasFilter("[LegacyContactId] IS NOT NULL");

        b.HasIndex(e => new { e.OwnerUserId, e.IsClosed });
        b.HasIndex(e => new { e.StageId, e.IsClosed });
        b.HasIndex(e => e.SourceId);
        b.HasIndex(e => e.TeamId);
        b.HasIndex(e => e.NextFollowUpAt);
        b.HasIndex(e => e.SlaDueAt).HasFilter("[SlaDueAt] IS NOT NULL");
        b.HasIndex(e => e.CreatedAt);
        b.HasIndex(e => e.LastActivityAt);
        b.HasIndex(e => e.UserId).HasFilter("[UserId] IS NOT NULL");
        b.HasIndex(e => e.PropertyId);
        b.HasIndex(e => e.ProjectId);
        // Explicitly NOT unique: a primary lead may absorb many secondaries (the FK convention would otherwise make it unique).
        b.HasIndex(e => e.MergedIntoLeadId).IsUnique(false);
        b.HasIndex(e => e.PreviousLeadId);

        b.Property(e => e.BudgetMin).HasPrecision(18, 2);
        b.Property(e => e.BudgetMax).HasPrecision(18, 2);
        b.Property(e => e.ExpectedValue).HasPrecision(18, 2);

        b.HasOne(e => e.Stage).WithMany().HasForeignKey(e => e.StageId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Source).WithMany().HasForeignKey(e => e.SourceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.LostReason).WithMany().HasForeignKey(e => e.LostReasonId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Team).WithMany().HasForeignKey(e => e.TeamId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Property).WithMany().HasForeignKey(e => e.PropertyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Project).WithMany().HasForeignKey(e => e.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.ServiceItem).WithMany().HasForeignKey(e => e.ServiceItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.MergedIntoLead).WithMany().HasForeignKey(e => e.MergedIntoLeadId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.PreviousLead).WithMany().HasForeignKey(e => e.PreviousLeadId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(e => e.TagMaps).WithOne(m => m.Lead).HasForeignKey(m => m.LeadId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class LeadStageConfiguration : IEntityTypeConfiguration<LeadStage>
{
    public void Configure(EntityTypeBuilder<LeadStage> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => e.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.IsActive, e.SortOrder });
    }
}

public class LeadSourceConfiguration : IEntityTypeConfiguration<LeadSource>
{
    public void Configure(EntityTypeBuilder<LeadSource> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => e.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.IsActive, e.SortOrder });
    }
}

public class LeadLostReasonConfiguration : IEntityTypeConfiguration<LeadLostReason>
{
    public void Configure(EntityTypeBuilder<LeadLostReason> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => new { e.IsActive, e.SortOrder });
    }
}

public class LeadTagConfiguration : IEntityTypeConfiguration<LeadTag>
{
    public void Configure(EntityTypeBuilder<LeadTag> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => e.NameEn).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

public class LeadTagMapConfiguration : IEntityTypeConfiguration<LeadTagMap>
{
    public void Configure(EntityTypeBuilder<LeadTagMap> b)
    {
        b.HasKey(e => new { e.LeadId, e.TagId });
        b.HasIndex(e => e.TagId);
        b.HasOne(e => e.Tag).WithMany().HasForeignKey(e => e.TagId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LeadTeamConfiguration : IEntityTypeConfiguration<LeadTeam>
{
    public void Configure(EntityTypeBuilder<LeadTeam> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => e.ManagerUserId);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.ManagerUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(e => e.Members).WithOne(m => m.Team).HasForeignKey(m => m.TeamId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class LeadTeamMemberConfiguration : IEntityTypeConfiguration<LeadTeamMember>
{
    public void Configure(EntityTypeBuilder<LeadTeamMember> b)
    {
        b.HasKey(e => new { e.TeamId, e.UserId });
        b.Property(e => e.UserId).HasMaxLength(128); // clustered key under 900 bytes (Identity ids are 36 chars); no FK to AspNetUsers because the lengths must match
        b.HasIndex(e => e.UserId);
    }
}

public class LeadSavedViewConfiguration : IEntityTypeConfiguration<LeadSavedView>
{
    public void Configure(EntityTypeBuilder<LeadSavedView> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => new { e.UserId, e.Name });
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LeadActivityConfiguration : IEntityTypeConfiguration<LeadActivity>
{
    public void Configure(EntityTypeBuilder<LeadActivity> b)
    {
        // Append-only. No FK to users on purpose: history must survive user deactivation.
        b.HasIndex(e => new { e.LeadId, e.OccurredAt });
        b.HasIndex(e => e.MessageId).HasFilter("[MessageId] IS NOT NULL");
        b.HasIndex(e => new { e.Type, e.OccurredAt });
        b.HasOne(e => e.Lead).WithMany().HasForeignKey(e => e.LeadId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class LeadTaskConfiguration : IEntityTypeConfiguration<LeadTask>
{
    public void Configure(EntityTypeBuilder<LeadTask> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => new { e.AssignedToUserId, e.Status, e.DueAt });
        b.HasIndex(e => new { e.LeadId, e.Status });
        b.HasIndex(e => new { e.Status, e.DueAt });
        b.HasOne(e => e.Lead).WithMany().HasForeignKey(e => e.LeadId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.AssignedToUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LeadDocumentConfiguration : IEntityTypeConfiguration<LeadDocument>
{
    public void Configure(EntityTypeBuilder<LeadDocument> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => e.LeadId);
        b.HasOne(e => e.Lead).WithMany().HasForeignKey(e => e.LeadId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class LeadConsentConfiguration : IEntityTypeConfiguration<LeadConsent>
{
    public void Configure(EntityTypeBuilder<LeadConsent> b)
    {
        b.HasIndex(e => e.LeadId);
        b.HasOne(e => e.Lead).WithMany().HasForeignKey(e => e.LeadId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class LeadSourceHistoryConfiguration : IEntityTypeConfiguration<LeadSourceHistory>
{
    public void Configure(EntityTypeBuilder<LeadSourceHistory> b)
    {
        b.HasIndex(e => new { e.LeadId, e.SubmittedAt });
        b.HasIndex(e => e.SourceId);
        b.HasOne(e => e.Lead).WithMany().HasForeignKey(e => e.LeadId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(e => e.Source).WithMany().HasForeignKey(e => e.SourceId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LeadAssignmentRuleConfiguration : IEntityTypeConfiguration<LeadAssignmentRule>
{
    public void Configure(EntityTypeBuilder<LeadAssignmentRule> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => new { e.IsActive, e.Priority });
        b.HasOne(e => e.Team).WithMany().HasForeignKey(e => e.TeamId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.AssignToUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(e => e.Pool).WithOne(m => m.Rule).HasForeignKey(m => m.RuleId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class LeadAssignmentPoolMemberConfiguration : IEntityTypeConfiguration<LeadAssignmentPoolMember>
{
    public void Configure(EntityTypeBuilder<LeadAssignmentPoolMember> b)
    {
        b.HasIndex(e => new { e.RuleId, e.UserId }).IsUnique();
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LeadScoreRuleConfiguration : IEntityTypeConfiguration<LeadScoreRule>
{
    public void Configure(EntityTypeBuilder<LeadScoreRule> b)
    {
        b.HasQueryFilter(e => !e.IsDeleted);
        b.HasIndex(e => new { e.IsActive, e.SortOrder });
    }
}

public class AiRunConfiguration : IEntityTypeConfiguration<AiRun>
{
    public void Configure(EntityTypeBuilder<AiRun> b)
    {
        b.Property(e => e.EstimatedCost).HasPrecision(18, 6);
        b.HasIndex(e => e.CreatedAt);
        b.HasIndex(e => new { e.UserId, e.CreatedAt });
        b.HasIndex(e => e.LeadId).HasFilter("[LeadId] IS NOT NULL");
    }
}

public class AiUsageConfiguration : IEntityTypeConfiguration<AiUsage>
{
    public void Configure(EntityTypeBuilder<AiUsage> b)
    {
        b.Property(e => e.EstimatedCost).HasPrecision(18, 6);
        b.HasIndex(e => new { e.Period, e.Provider }).IsUnique();
    }
}
