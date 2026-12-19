using System.Reflection;

namespace BpBastion.Infrastructure.Persistence;

/// <summary>
/// Reads the T-SQL scripts embedded from <c>db/migrations-sql</c> (ADR 0012). Names are relative to that folder,
/// with <c>/</c> or <c>\</c> as separator, e.g. <c>001_vw_SessionAverage.sql</c> or <c>down/S04a_drop_stats_objects.sql</c>.
/// </summary>
internal static class SqlScripts
{
    private const string Prefix = "BpBastion.Sql.";

    public static string Read(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        var assembly = typeof(SqlScripts).Assembly;
        var resourceName = Prefix + relativePath.Replace('/', '\\');
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? assembly.GetManifestResourceStream(Prefix + relativePath.Replace('\\', '/'))
            ?? throw new InvalidOperationException($"Embedded SQL script '{relativePath}' was not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
