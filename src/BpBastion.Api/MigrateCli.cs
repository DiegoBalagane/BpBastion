using BpBastion.Infrastructure;

namespace BpBastion.Api;

/// <summary>
/// <c>dotnet BpBastion.Api.dll migrate</c>: applies pending migrations and exits (ADR 0041). The deploy step runs it with
/// the migrator login, so the running Api and Worker need no permission to change the schema.
/// </summary>
internal static class MigrateCli
{
    public const string Verb = "migrate";

    public static async Task RunAsync()
    {
        var configuration = Host.CreateApplicationBuilder().Configuration;
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddSimpleConsole().SetMinimumLevel(LogLevel.Warning));
        services.AddInfrastructure(configuration);
        await using var provider = services.BuildServiceProvider();
        await provider.MigrateDatabaseAsync();
        await Console.Out.WriteLineAsync("Database is up to date.");
    }
}
