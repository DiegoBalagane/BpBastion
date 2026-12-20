using BpBastion.Infrastructure.Reminders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BpBastion.Infrastructure.Persistence.Configurations;

internal sealed class ReminderSentConfiguration : IEntityTypeConfiguration<ReminderSent>
{
    public void Configure(EntityTypeBuilder<ReminderSent> builder)
    {
        builder.ToTable("ReminderSent", t => t.HasCheckConstraint("CK_ReminderSent_Slot", "[Slot] IN (1, 2)"));
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.UserId).IsRequired();
        builder.Property(r => r.LocalDate).HasColumnType("date").IsRequired();
        builder.Property(r => r.Slot).HasColumnType("tinyint").IsRequired();
        builder.Property(r => r.DueAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(0)").IsRequired();
        builder.Property(r => r.CreatedAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)").IsRequired();

        // The idempotency key (spec 5.4.C). Its seek also serves the NOT EXISTS in usp_GetMissingSlots.
        builder.HasIndex(r => new { r.UserId, r.LocalDate, r.Slot }).IsUnique().HasDatabaseName("UX_ReminderSent_UserId_LocalDate_Slot");
    }
}

internal sealed class TimeZoneMapConfiguration : IEntityTypeConfiguration<TimeZoneMapEntry>
{
    public void Configure(EntityTypeBuilder<TimeZoneMapEntry> builder)
    {
        builder.ToTable("TimeZoneMap");
        builder.HasKey(m => m.IanaId);
        builder.Property(m => m.IanaId).HasColumnType("varchar(64)").HasMaxLength(64).ValueGeneratedNever();
        builder.Property(m => m.WindowsId).HasColumnType("nvarchar(128)").HasMaxLength(128).IsRequired();
    }
}
