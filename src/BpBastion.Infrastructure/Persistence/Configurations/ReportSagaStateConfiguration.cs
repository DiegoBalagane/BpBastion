using BpBastion.Infrastructure.Reports;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BpBastion.Infrastructure.Persistence.Configurations;

/// <summary><c>bp.ReportSagaState</c> (spec 5.6, ADR 0022): MassTransit EF saga repository, optimistic concurrency.</summary>
internal sealed class ReportSagaStateConfiguration : IEntityTypeConfiguration<ReportSagaState>
{
    public const int StateMaxLength = 32;
    public const int KeyMaxLength = 260;

    public void Configure(EntityTypeBuilder<ReportSagaState> builder)
    {
        builder.ToTable("ReportSagaState", t =>
            t.HasCheckConstraint("CK_ReportSagaState_RangeOrdered", "[RangeFrom] <= [RangeTo]"));

        builder.HasKey(s => s.CorrelationId);
        builder.Property(s => s.CorrelationId).ValueGeneratedNever();
        builder.Property(s => s.CurrentState).HasColumnType($"varchar({StateMaxLength})").IsRequired();
        builder.Property(s => s.UserId).IsRequired();
        builder.Property(s => s.RangeFrom).HasColumnType("date").IsRequired();
        builder.Property(s => s.RangeTo).HasColumnType("date").IsRequired();
        builder.Property(s => s.RequestedAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)").IsRequired();
        builder.Property(s => s.UpdatedAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)").IsRequired();
        builder.Property(s => s.CompletedAtUtc).HasConversion<NullableUtcInstantConverter>().HasColumnType("datetime2(3)");
        builder.Property(s => s.FailedAtUtc).HasConversion<NullableUtcInstantConverter>().HasColumnType("datetime2(3)");
        builder.Property(s => s.FailureCode).HasColumnType("varchar(32)");
        builder.Property(s => s.FailedStep).HasColumnType("varchar(16)");
        builder.Property(s => s.FailureDetail).HasColumnType("varchar(200)");
        builder.Property(s => s.DataKey).HasColumnType($"nvarchar({KeyMaxLength})");
        builder.Property(s => s.PdfKey).HasColumnType($"nvarchar({KeyMaxLength})");
        builder.Property(s => s.TimeoutTokenId);
        builder.Property(s => s.RowVersion).IsRowVersion();

        // Export, erasure and a future report list: one user, newest first.
        builder.HasIndex(s => new { s.UserId, s.RequestedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_ReportSagaState_UserId_RequestedAtUtc");
    }
}
