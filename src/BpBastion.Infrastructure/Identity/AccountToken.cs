using BpBastion.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BpBastion.Infrastructure.Identity;

public enum AccountTokenPurpose : byte
{
    EmailConfirmation = 1,
    PasswordReset = 2,
    EmailChange = 3,
    RecoveryCode = 4,
}

/// <summary>
/// A single-use secret of an account: an e-mailed link or an MFA recovery code (ADR 0039). Only the SHA-256 is stored.
/// A link row is written by the Api without a hash; the Worker generates the token when it sends the e-mail, so the
/// token never passes through the broker.
/// </summary>
public sealed class AccountToken
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public AccountTokenPurpose Purpose { get; init; }

    public byte[]? TokenHash { get; set; }

    /// <summary>The address waiting for confirmation (<see cref="AccountTokenPurpose.EmailChange"/> only).</summary>
    public string? NewEmail { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }

    public DateTimeOffset ExpiresAtUtc { get; init; }

    public DateTimeOffset? UsedAtUtc { get; set; }
}

/// <summary>One server-side operator action on an account (role granted or revoked, MFA reset).</summary>
public sealed class AdminAuditEntry
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public string Action { get; init; } = string.Empty;

    /// <summary>Operating-system account that ran the command.</summary>
    public string Operator { get; init; } = string.Empty;

    public DateTimeOffset AtUtc { get; init; }
}

internal sealed class AccountTokenConfiguration : IEntityTypeConfiguration<AccountToken>
{
    public void Configure(EntityTypeBuilder<AccountToken> builder)
    {
        builder.ToTable("AccountToken", "auth");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.TokenHash).HasColumnType("binary(32)");
        builder.Property(t => t.NewEmail).HasMaxLength(254);
        builder.Property(t => t.CreatedAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)");
        builder.Property(t => t.ExpiresAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)");
        builder.Property(t => t.UsedAtUtc).HasConversion<NullableUtcInstantConverter>().HasColumnType("datetime2(3)");

        builder.HasIndex(t => t.TokenHash).IsUnique().HasFilter("[TokenHash] IS NOT NULL").HasDatabaseName("UX_AccountToken_TokenHash");
        builder.HasIndex(t => new { t.UserId, t.Purpose }).HasDatabaseName("IX_AccountToken_UserId_Purpose");

        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AdminAuditEntryConfiguration : IEntityTypeConfiguration<AdminAuditEntry>
{
    public void Configure(EntityTypeBuilder<AdminAuditEntry> builder)
    {
        builder.ToTable("AdminAudit", "auth");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Action).HasMaxLength(20).IsRequired();
        builder.Property(t => t.Operator).HasMaxLength(128).IsRequired();
        builder.Property(t => t.AtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)");
        builder.HasIndex(t => t.UserId).HasDatabaseName("IX_AdminAudit_UserId");
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
