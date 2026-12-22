using BpBastion.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BpBastion.Infrastructure.Identity;

/// <summary>
/// One consent given by one account (ADR 0043). Rows are kept after withdrawal as the proof of what was accepted and
/// when (GDPR art. 7(1)); they disappear with the account.
/// </summary>
public sealed class HealthDataConsent
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public string Version { get; init; } = string.Empty;

    public DateTimeOffset GrantedAtUtc { get; init; }

    public DateTimeOffset? WithdrawnAtUtc { get; set; }
}

internal sealed class HealthDataConsentConfiguration : IEntityTypeConfiguration<HealthDataConsent>
{
    public void Configure(EntityTypeBuilder<HealthDataConsent> builder)
    {
        builder.ToTable("HealthDataConsent", "auth");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Version).HasMaxLength(20).IsRequired();
        builder.Property(c => c.GrantedAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)");
        builder.Property(c => c.WithdrawnAtUtc).HasConversion<NullableUtcInstantConverter>().HasColumnType("datetime2(3)");

        // At most one consent in force per account.
        builder.HasIndex(c => c.UserId)
            .IsUnique()
            .HasFilter("[WithdrawnAtUtc] IS NULL")
            .HasDatabaseName("UX_HealthDataConsent_Active");
        builder.HasIndex(c => new { c.UserId, c.GrantedAtUtc }).HasDatabaseName("IX_HealthDataConsent_UserId_GrantedAtUtc");

        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
