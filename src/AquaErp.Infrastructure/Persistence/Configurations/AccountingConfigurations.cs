using AquaErp.Domain.Entities.Accounting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AquaErp.Infrastructure.Persistence.Configurations;

public sealed class ChartOfAccountConfiguration : IEntityTypeConfiguration<ChartOfAccount>
{
    public void Configure(EntityTypeBuilder<ChartOfAccount> b)
    {
        b.ToTable("ChartOfAccounts");
        b.HasIndex(x => x.AccountCode).IsUnique();
        b.HasIndex(x => x.AccountType);
        b.Property(x => x.AccountCode).HasMaxLength(30);
        b.Property(x => x.AccountName).HasMaxLength(150);

        b.HasOne(x => x.Parent).WithMany(x => x.Children)
            .HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class GlAccountMappingConfiguration : IEntityTypeConfiguration<GlAccountMapping>
{
    public void Configure(EntityTypeBuilder<GlAccountMapping> b)
    {
        b.ToTable("GlAccountMappings");
        // Exactly one row per slot. The seeder inserts every slot so the table is never empty,
        // which is the failure mode the legacy system fell into.
        b.HasIndex(x => x.Slot).IsUnique();
        b.Property(x => x.Description).HasMaxLength(200);

        b.HasOne(x => x.Account).WithMany()
            .HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FiscalPeriodConfiguration : IEntityTypeConfiguration<FiscalPeriod>
{
    public void Configure(EntityTypeBuilder<FiscalPeriod> b)
    {
        b.ToTable("FiscalPeriods");
        b.HasIndex(x => new { x.Year, x.Month }).IsUnique();
        b.HasIndex(x => new { x.StartDate, x.EndDate });
    }
}

public sealed class JournalEntryConfiguration : IEntityTypeConfiguration<JournalEntry>
{
    public void Configure(EntityTypeBuilder<JournalEntry> b)
    {
        b.ToTable("JournalEntries");
        b.HasIndex(x => x.JournalNo).IsUnique();
        b.HasIndex(x => x.JournalDate);
        // Lets a document find its own journal without a scan, used by cancellation.
        b.HasIndex(x => new { x.SourceTransactionType, x.SourceDocumentId });
        b.Property(x => x.JournalNo).HasMaxLength(40);
        b.Property(x => x.SourceDocumentNo).HasMaxLength(40);
        b.Property(x => x.Narration).HasMaxLength(500);

        b.HasOne(x => x.FiscalPeriod).WithMany()
            .HasForeignKey(x => x.FiscalPeriodId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ReversalOfJournal).WithMany()
            .HasForeignKey(x => x.ReversalOfJournalId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne(x => x.JournalEntry)
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class JournalEntryLineConfiguration : IEntityTypeConfiguration<JournalEntryLine>
{
    public void Configure(EntityTypeBuilder<JournalEntryLine> b)
    {
        b.ToTable("JournalEntryLines");
        // The profit and loss aggregates by account across a date range; this is its index.
        b.HasIndex(x => x.AccountId);
        b.Property(x => x.Description).HasMaxLength(300);

        b.HasOne(x => x.Account).WithMany()
            .HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}
