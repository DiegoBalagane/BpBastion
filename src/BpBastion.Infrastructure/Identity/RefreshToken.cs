using BpBastion.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BpBastion.Infrastructure.Identity;

/// <summary>
/// One link of a rotating refresh-token chain (a "family" per login). Only the SHA-256 of the random token is
/// stored; the token itself exists only in the client's cookie.
/// </summary>
public sealed class RefreshToken
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public Guid FamilyId { get; init; }

    public byte[] TokenHash { get; init; } = [];

    /// <summary>The session passed a second factor; carried over to every rotation of the family.</summary>
    public bool MfaVerified { get; set; }

    public DateTimeOffset CreatedAtUtc { get; init; }

    public DateTimeOffset ExpiresAtUtc { get; init; }

    /// <summary>Hard end of the family regardless of rotation, so a stolen chain cannot live forever.</summary>
    public DateTimeOffset FamilyExpiresAtUtc { get; init; }

    public DateTimeOffset? UsedAtUtc { get; set; }

    public DateTimeOffset? RevokedAtUtc { get; set; }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshToken", "auth");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.TokenHash).HasColumnType("binary(32)").IsRequired();
        builder.Property(t => t.CreatedAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)");
        builder.Property(t => t.ExpiresAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)");
        builder.Property(t => t.FamilyExpiresAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)");
        builder.Property(t => t.UsedAtUtc).HasConversion<NullableUtcInstantConverter>().HasColumnType("datetime2(3)");
        builder.Property(t => t.RevokedAtUtc).HasConversion<NullableUtcInstantConverter>().HasColumnType("datetime2(3)");

        builder.HasIndex(t => t.TokenHash).IsUnique().HasDatabaseName("UX_RefreshToken_TokenHash");
        builder.HasIndex(t => t.FamilyId).HasDatabaseName("IX_RefreshToken_FamilyId");
        builder.HasIndex(t => t.UserId).HasDatabaseName("IX_RefreshToken_UserId");

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
