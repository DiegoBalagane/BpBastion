using BpBastion.Infrastructure;
using BpBastion.Infrastructure.Identity;

namespace BpBastion.Api;

/// <summary>
/// <c>dotnet BpBastion.Api.dll admin grant|revoke|reset-mfa --email someone@example.com</c>: operator actions run on
/// the server with the Api's own configuration (ADR 0039). No web server and no HTTP surface.
/// </summary>
internal static class AdminCli
{
    public const string Verb = "admin";

    private const string Usage = "Usage: admin grant|revoke|reset-mfa --email <address>";

    public static async Task<int> RunAsync(string[] args)
    {
        if (args is not [Verb, var action, "--email", var email]
            || action is not (AdminAccountCommands.Grant or AdminAccountCommands.Revoke or AdminAccountCommands.ResetMfa))
        {
            await Console.Error.WriteLineAsync(Usage);
            return 2;
        }

        var configuration = Host.CreateApplicationBuilder().Configuration;
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddSimpleConsole().SetMinimumLevel(LogLevel.Warning));
        services.AddInfrastructure(configuration);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        var outcome = await scope.ServiceProvider.GetRequiredService<AdminAccountCommands>()
            .ExecuteAsync(action, email, Environment.UserName, CancellationToken.None);
        var message = outcome switch
        {
            AdminCommandOutcome.Done => "Done. The account has to sign in again.",
            AdminCommandOutcome.UnknownAccount => "No account has this e-mail address.",
            _ => "The e-mail address of the account is not confirmed yet.",
        };
        await Console.Out.WriteLineAsync(message);
        return outcome == AdminCommandOutcome.Done ? 0 : 1;
    }
}
