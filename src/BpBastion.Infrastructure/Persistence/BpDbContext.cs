using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;
using BpBastion.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Persistence;

public sealed class BpDbContext(DbContextOptions<BpDbContext> options) : DbContext(options)
{
    public const string Schema = "bp";

    public DbSet<MeasurementDay> MeasurementDays => Set<MeasurementDay>();

    public DbSet<UserSettings> UserSettings => Set<UserSettings>();

    public DbSet<Alert> Alerts => Set<Alert>();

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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BpDbContext).Assembly);
    }

    /// <summary>
    /// Keeps two aggregate-level promises that plain EF change tracking does not give:
    /// insertion order of readings (Ordinal) and a RowVersion check when only children changed.
    /// </summary>
    private void PrepareAggregateWrites()
    {
        ChangeTracker.DetectChanges();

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
}
