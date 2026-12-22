using BpBastion.Domain.Measurements;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BpBastion.Infrastructure.Persistence.Configurations;

internal sealed class ReadingConfiguration : IEntityTypeConfiguration<Reading>
{
    public const string Ordinal = nameof(Ordinal);
    public const string OwnerUserId = "UserId";

    public void Configure(EntityTypeBuilder<Reading> builder)
    {
        builder.ToTable("Reading", t =>
        {
            // BR-14: corrections and removals are kept in bp.ReadingRevision by trigger trg_Reading_Revision (ADR 0017).
            t.HasTrigger("trg_Reading_Revision");

            // Defense in depth for BR-1 / BR-2 (the domain is the primary guard).
            t.HasCheckConstraint(
                "CK_Reading_Systolic",
                $"[Systolic] BETWEEN {PlausibleRanges.SystolicMin} AND {PlausibleRanges.SystolicMax}");
            t.HasCheckConstraint(
                "CK_Reading_Diastolic",
                $"[Diastolic] BETWEEN {PlausibleRanges.DiastolicMin} AND {PlausibleRanges.DiastolicMax}");
            t.HasCheckConstraint("CK_Reading_SystolicAboveDiastolic", "[Systolic] > [Diastolic]");
            t.HasCheckConstraint(
                "CK_Reading_Pulse",
                $"[Pulse] IS NULL OR [Pulse] BETWEEN {PlausibleRanges.PulseMin} AND {PlausibleRanges.PulseMax}");
            t.HasCheckConstraint("CK_Reading_Ordinal", "[Ordinal] >= 1");
        });

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasConversion<ReadingIdConverter>().ValueGeneratedNever();
        builder.Property(r => r.MeasuredAtUtc)
            .HasConversion<UtcInstantConverter>()
            .HasColumnType("datetime2(3)")
            .IsRequired();
        builder.Property(r => r.IsBackfilled).IsRequired();

        // Insertion order inside the session; assigned by BpDbContext on insert, never reused.
        builder.Property<int>(Ordinal).IsRequired();

        // Denormalised owner (ADR 0017); lives on in the revision history (<c>bp.ReadingRevision</c>).
        builder.Property<BpBastion.Domain.Common.UserId>(OwnerUserId).HasConversion<UserIdConverter>().IsRequired();

        builder.ComplexProperty(r => r.Values, values =>
        {
            values.ComplexProperty(v => v.BloodPressure, bp =>
            {
                bp.Property(b => b.Systolic).HasColumnName("Systolic").IsRequired();
                bp.Property(b => b.Diastolic).HasColumnName("Diastolic").IsRequired();
                bp.Ignore(b => b.PulsePressure);
            });
            values.Property(v => v.Pulse).HasColumnName("Pulse").HasConversion<PulseConverter>();
            values.Property(v => v.Note)
                .HasColumnName("Note")
                .HasConversion<ReadingNoteConverter>()
                .HasMaxLength(ReadingNote.MaxLength);
        });
        // FK index. EF cannot express INCLUDE over complex-type columns, so the migration creates it as
        // INCLUDE (Systolic, Diastolic, Pulse, MeasuredAtUtc, Ordinal) by hand (covering index, S02 item 3).
        // If this index is ever changed in the model, re-apply the INCLUDE list in the new migration.
        builder.HasIndex("SessionId").HasDatabaseName("IX_Reading_SessionId");

        builder.Ignore(r => r.BloodPressure);
        builder.Ignore(r => r.Pulse);
        builder.Ignore(r => r.Note);
    }
}
