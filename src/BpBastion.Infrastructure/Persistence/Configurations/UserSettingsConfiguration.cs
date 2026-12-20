using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BpBastion.Infrastructure.Persistence.Configurations;

internal sealed class UserSettingsConfiguration : IEntityTypeConfiguration<UserSettings>
{
    public void Configure(EntityTypeBuilder<UserSettings> builder)
    {
        builder.ToTable("UserSettings", t => t.HasCheckConstraint(
            "CK_UserSettings_GraceMinutes",
            "[GraceMinutes] BETWEEN 0 AND 1440"));

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("UserId").HasConversion<UserIdConverter>().ValueGeneratedNever();
        builder.Property(s => s.TimeZoneId).HasColumnType("varchar(64)").HasMaxLength(64).IsRequired();
        builder.Property(s => s.MorningSlotTime).HasColumnType("time(0)").IsRequired();
        builder.Property(s => s.EveningSlotTime).HasColumnType("time(0)").IsRequired();
        builder.Property(s => s.GraceMinutes).IsRequired();
        builder.Property(s => s.ReminderOptOut).IsRequired();

        builder.OwnsOne(s => s.Thresholds, t =>
        {
            t.ToTable("ThresholdProfile", table =>
            {
                table.HasCheckConstraint(
                    "CK_ThresholdProfile_Systolic",
                    $"[NormalSystolicBelow] <= [ElevatedSystolicFrom] AND [ElevatedSystolicFrom] < [CriticalSystolicFrom] "
                    + $"AND [NormalSystolicBelow] BETWEEN {PlausibleRanges.SystolicMin} AND {PlausibleRanges.SystolicMax} "
                    + $"AND [CriticalSystolicFrom] BETWEEN {PlausibleRanges.SystolicMin} AND {PlausibleRanges.SystolicMax}");
                table.HasCheckConstraint(
                    "CK_ThresholdProfile_Diastolic",
                    $"[NormalDiastolicBelow] <= [ElevatedDiastolicFrom] AND [ElevatedDiastolicFrom] < [CriticalDiastolicFrom] "
                    + $"AND [NormalDiastolicBelow] BETWEEN {PlausibleRanges.DiastolicMin} AND {PlausibleRanges.DiastolicMax} "
                    + $"AND [CriticalDiastolicFrom] BETWEEN {PlausibleRanges.DiastolicMin} AND {PlausibleRanges.DiastolicMax}");
            });
            t.Property(p => p.NormalSystolicBelow).IsRequired();
            t.Property(p => p.NormalDiastolicBelow).IsRequired();
            t.Property(p => p.ElevatedSystolicFrom).IsRequired();
            t.Property(p => p.ElevatedDiastolicFrom).IsRequired();
            t.Property(p => p.CriticalSystolicFrom).IsRequired();
            t.Property(p => p.CriticalDiastolicFrom).IsRequired();
            t.WithOwner().HasForeignKey("UserId");
            t.Property<BpBastion.Domain.Common.UserId>("UserId").HasConversion<UserIdConverter>();
        });
        builder.Navigation(s => s.Thresholds).IsRequired();

        builder.Ignore(s => s.DomainEvents);
    }
}
