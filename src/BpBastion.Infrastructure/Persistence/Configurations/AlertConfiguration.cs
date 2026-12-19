using BpBastion.Domain.Analysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BpBastion.Infrastructure.Persistence.Configurations;

internal sealed class AlertConfiguration : IEntityTypeConfiguration<Alert>
{
    public void Configure(EntityTypeBuilder<Alert> builder)
    {
        builder.ToTable("Alert", t =>
        {
            t.HasCheckConstraint("CK_Alert_WindowOrdered", "[WindowFrom] <= [WindowTo]");
            t.HasCheckConstraint("CK_Alert_EvidenceJson", "ISJSON([Evidence]) = 1");
            t.HasCheckConstraint("CK_Alert_Status", $"[Status] IN ({(byte)AlertStatus.Open}, {(byte)AlertStatus.Acknowledged}, {(byte)AlertStatus.Superseded})");
        });

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasConversion<AlertIdConverter>().ValueGeneratedNever();
        builder.Property(a => a.UserId).HasConversion<UserIdConverter>().IsRequired();
        builder.Property(a => a.DetectorId)
            .HasConversion<DetectorIdConverter>()
            .HasColumnType($"varchar({DetectorId.MaxLength})")
            .IsRequired();
        builder.Property(a => a.Type).HasConversion<byte>().HasColumnType("tinyint").IsRequired();
        builder.Property(a => a.Severity).HasConversion<byte>().HasColumnType("tinyint").IsRequired();
        builder.Property(a => a.Status).HasConversion<byte>().HasColumnType("tinyint").IsRequired();
        builder.Property(a => a.WindowFrom).HasColumnType("date").IsRequired();
        builder.Property(a => a.WindowTo).HasColumnType("date").IsRequired();
        builder.Property(a => a.OccurredAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)").IsRequired();
        builder.Property(a => a.CreatedAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)").IsRequired();
        builder.Property(a => a.AcknowledgedAtUtc).HasConversion<NullableUtcInstantConverter>().HasColumnType("datetime2(3)");
        builder.Property(a => a.Explanation).HasMaxLength(500).IsRequired();
        builder.Property(a => a.Evidence)
            .HasColumnName("Evidence")
            .HasConversion(new EvidenceConverter(), new EvidenceComparer())
            .HasColumnType("nvarchar(2000)")
            .IsRequired();
        builder.Property(a => a.DedupKey)
            .HasColumnType($"varchar({Alert.DedupKeyMaxLength})")
            .IsRequired();

        // BR-13: the same (user, detector, window, subject) is stored once; the key starts with the user id.
        builder.HasIndex(a => a.DedupKey).IsUnique().HasDatabaseName("UX_Alert_DedupKey");

        // The list endpoint: one user, optional status, newest first.
        builder.HasIndex(a => new { a.UserId, a.Status, a.OccurredAtUtc })
            .IsDescending(false, false, true)
            .HasDatabaseName("IX_Alert_UserId_Status_OccurredAtUtc");

        builder.Ignore(a => a.Window);
        builder.Ignore(a => a.DomainEvents);
    }
}
