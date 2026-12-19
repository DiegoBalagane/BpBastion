using BpBastion.Domain.Measurements;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BpBastion.Infrastructure.Persistence.Configurations;

internal sealed class MeasurementSessionConfiguration : IEntityTypeConfiguration<MeasurementSession>
{
    public void Configure(EntityTypeBuilder<MeasurementSession> builder)
    {
        builder.ToTable("Session", t => t.HasCheckConstraint(
            "CK_Session_Slot",
            $"[Slot] IN ({(byte)Slot.Morning}, {(byte)Slot.Evening})"));

        // The domain entity has no identity of its own; the key is a persistence detail.
        builder.Property<Guid>("Id").ValueGeneratedOnAdd();
        builder.HasKey("Id");
        builder.Property<MeasurementDayId>("DayId").HasConversion<MeasurementDayIdConverter>();

        builder.Property(s => s.Slot).HasConversion<byte>().HasColumnType("tinyint").IsRequired();

        // BR-3: at most one session per (day, slot).
        builder.HasIndex("DayId", nameof(MeasurementSession.Slot))
            .IsUnique()
            .HasDatabaseName("UX_Session_DayId_Slot");

        builder.HasMany(s => s.Readings)
            .WithOne()
            .HasForeignKey("SessionId")
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(s => s.Readings).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Ignore(s => s.Average);
    }
}
