using BpBastion.Domain.Measurements;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BpBastion.Infrastructure.Persistence.Configurations;

internal sealed class MeasurementDayConfiguration : IEntityTypeConfiguration<MeasurementDay>
{
    public const string RowVersion = nameof(RowVersion);

    public void Configure(EntityTypeBuilder<MeasurementDay> builder)
    {
        builder.ToTable("MeasurementDay");

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasConversion<MeasurementDayIdConverter>().ValueGeneratedNever();
        builder.Property(d => d.UserId).HasConversion<UserIdConverter>().IsRequired();
        builder.Property(d => d.LocalDate).HasColumnType("date").IsRequired();

        // Infrastructure-only concurrency token (ADR 0004); the context bumps it for child-only changes.
        builder.Property<byte[]>(RowVersion).IsRowVersion().IsRequired();

        // One day per user and date; INCLUDE makes the history lookup covering (S02 task item 3).
        builder.HasIndex(d => new { d.UserId, d.LocalDate })
            .IsUnique()
            .IncludeProperties(d => d.Id)
            .HasDatabaseName("UX_MeasurementDay_UserId_LocalDate");

        builder.HasMany(d => d.Sessions)
            .WithOne()
            .HasForeignKey("DayId")
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(d => d.Sessions).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Ignore(d => d.Average);
        builder.Ignore(d => d.DomainEvents);
    }
}
