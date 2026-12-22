using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;
using BpBastion.Infrastructure.Identity;
using MassTransit;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using BpBastion.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Persistence;

public sealed class BpDbContext(DbContextOptions<BpDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public const string Schema = "bp";

    public DbSet<MeasurementDay> MeasurementDays => Set<MeasurementDay>();

    public DbSet<UserSettings> UserSettings => Set<UserSettings>();

    public DbSet<Alert> Alerts => Set<Alert>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    /// <summary>E-mail links and MFA recovery codes (ADR 0040), stored as hashes.</summary>
    public DbSet<AccountToken> AccountTokens => Set<AccountToken>();

    public DbSet<AdminAuditEntry> AdminAudit => Set<AdminAuditEntry>();

    /// <summary>Consents to processing health data (ADR 0043).</summary>
    public DbSet<HealthDataConsent> HealthDataConsents => Set<HealthDataConsent>();

    /// <summary>Doctor report saga rows (ADR 0022); written by the saga, inserted and read by the Api.</summary>
    public DbSet<BpBastion.Infrastructure.Reports.ReportSagaState> ReportSagas => Set<BpBastion.Infrastructure.Reports.ReportSagaState>();

    /// <summary>Idempotency keys of slot reminders (ADR 0024).</summary>
    public DbSet<BpBastion.Infrastructure.Reminders.ReminderSent> Reminders => Set<BpBastion.Infrastructure.Reminders.ReminderSent>();

    /// <summary>Fixed id so the seeded Admin role is identical in every environment.</summary>
    public static readonly Guid AdminRoleId = new("5f0c1b7e-3c1a-4d57-9a0e-2b1d6a7c8e01");

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        PrepareAggregateWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        PrepareAggregateWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.HasDefaultSchema(Schema);
        base.OnModelCreating(builder);
        builder.Entity<ApplicationUser>(b =>
        {
            b.ToTable("User", "auth");
            b.Property(u => u.DisplayName).HasMaxLength(80).IsRequired();
            b.Property(u => u.CreatedAtUtc).HasConversion<UtcInstantConverter>().HasColumnType("datetime2(3)");
        });
        builder.Entity<IdentityRole<Guid>>(b =>
        {
            b.ToTable("Role", "auth");
            b.HasData(new IdentityRole<Guid> { Id = AdminRoleId, Name = "Admin", NormalizedName = "ADMIN", ConcurrencyStamp = "admin-role-v1" });
        });
        builder.Entity<IdentityUserRole<Guid>>().ToTable("UserRole", "auth");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaim", "auth");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogin", "auth");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaim", "auth");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("UserToken", "auth");
        builder.ApplyConfigurationsFromAssembly(typeof(BpDbContext).Assembly);

        // MassTransit transactional outbox and consumer inbox (NFR-REL, ADR 0018), in the default schema "bp".
        builder.AddInboxStateEntity();
        builder.AddOutboxMessageEntity();
        builder.AddOutboxStateEntity();
    }

    /// <summary>
    /// Keeps two aggregate-level promises that plain EF change tracking does not give:
    /// insertion order of readings (Ordinal) and a RowVersion check when only children changed.
    /// </summary>
    private void PrepareAggregateWrites()
    {
        ChangeTracker.DetectChanges();

        StampReadingOwners();

        foreach (var sessionEntry in ChangeTracker.Entries<MeasurementSession>())
        {
            if (sessionEntry.State == EntityState.Deleted)
            {
                continue;
            }

            var highest = 0;
            var inserted = new List<Microsoft.EntityFrameworkCore.ChangeTracking.PropertyEntry>();
            foreach (var reading in sessionEntry.Entity.Readings)
            {
                var entry = Entry(reading);
                var ordinal = entry.Property<int>(ReadingConfiguration.Ordinal);
                if (entry.State == EntityState.Added)
                {
                    inserted.Add(ordinal);
                }
                else
                {
                    highest = Math.Max(highest, ordinal.CurrentValue);
                }
            }

            foreach (var ordinal in inserted)
            {
                ordinal.CurrentValue = ++highest;
            }
        }

        // A child-only change would leave the root row untouched, so RowVersion would never guard the invariant
        // "max 3 readings per session". Touching the root forces the version check and bump.
        var changedChildren = ChangeTracker.Entries()
            .Where(e => e.State != EntityState.Unchanged && e.Entity is MeasurementSession or Reading)
            .ToList();
        if (changedChildren.Count == 0)
        {
            return;
        }

        foreach (var dayEntry in ChangeTracker.Entries<MeasurementDay>().Where(e => e.State == EntityState.Unchanged))
        {
            if (dayEntry.Entity.Sessions.Any(s => Entry(s).State != EntityState.Unchanged
                || s.Readings.Any(r => Entry(r).State != EntityState.Unchanged)))
            {
                dayEntry.Property(d => d.UserId).IsModified = true;
            }
        }
    }

    /// <summary>
    /// Copies the owning user onto every new reading (ADR 0017): the revision history keeps it, so erasure and export
    /// can find revisions of readings whose session or day no longer exists.
    /// </summary>
    private void StampReadingOwners()
    {
        var added = ChangeTracker.Entries<Reading>().Where(e => e.State == EntityState.Added).ToList();
        if (added.Count == 0)
        {
            return;
        }

        var owners = ChangeTracker.Entries<MeasurementDay>().ToDictionary(e => e.Entity.Id, e => e.Entity.UserId);
        var sessionDays = ChangeTracker.Entries<MeasurementSession>()
            .ToDictionary(e => e.Property<Guid>("Id").CurrentValue, e => e.Property<MeasurementDayId>("DayId").CurrentValue);
        foreach (var entry in added)
        {
            var sessionId = entry.Property<Guid>("SessionId").CurrentValue;
            if (!sessionDays.TryGetValue(sessionId, out var dayId) || !owners.TryGetValue(dayId, out var userId))
            {
                throw new InvalidOperationException("A new reading was saved without its owning day being tracked.");
            }

            entry.Property<BpBastion.Domain.Common.UserId>(ReadingConfiguration.OwnerUserId).CurrentValue = userId;
        }
    }
}
