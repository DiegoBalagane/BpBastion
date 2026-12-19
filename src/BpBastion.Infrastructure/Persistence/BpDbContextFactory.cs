using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BpBastion.Infrastructure.Persistence;

/// <summary>
/// Design-time only (<c>dotnet ef</c>). Scaffolding a migration never opens a connection, so the placeholder
/// below carries no credentials; set <c>ConnectionStrings__BpBastion</c> to run <c>database update</c>.
/// </summary>
internal sealed class BpDbContextFactory : IDesignTimeDbContextFactory<BpDbContext>
{
    public BpDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__BpBastion")
            ?? "Server=localhost,1433;Database=BpBastion;Integrated Security=false;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<BpDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", BpDbContext.Schema))
            .Options;
        return new BpDbContext(options);
    }
}
