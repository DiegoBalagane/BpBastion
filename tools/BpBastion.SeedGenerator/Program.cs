using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using BpBastion.SeedGenerator;

// BP Bastion seed generator CLI (US-9). Two modes:
//   print : --scenario <name> [--end yyyy-MM-dd] [--seed n] [--out file]   -> canonical CSV, no network
//   seed  : --scenario <name> --api <url> [--user <guid>]                  -> POST /api/dev/seed (Development API)
// Synthetic data only. Real measurements belong in local-data/ and are never committed.

const string Usage = """
    Usage:
      dotnet run --project tools/BpBastion.SeedGenerator -- --list
      dotnet run --project tools/BpBastion.SeedGenerator -- --scenario <name> [--end yyyy-MM-dd] [--seed <int>] [--out <file>]
      dotnet run --project tools/BpBastion.SeedGenerator -- --scenario <name> --api <url> [--user <guid>]

    With --api the CLI asks a Development API to replace the dev user's data through the real handlers.
    --user is a safety check: the API refuses (409) when the dev user it runs as is a different one.
    """;

try
{
    return await RunAsync(args);
}
catch (ArgumentException ex)
{
    await Console.Error.WriteLineAsync(ex.Message);
    await Console.Error.WriteLineAsync(Usage);
    return 2;
}
catch (HttpRequestException ex)
{
    await Console.Error.WriteLineAsync($"Request failed: {ex.Message}");
    return 1;
}

static async Task<int> RunAsync(string[] args)
{
    var options = ParseOptions(args);

    if (options.ContainsKey("list"))
    {
        foreach (var name in SeedScenarioNames.All)
        {
            Console.WriteLine(name);
        }

        return 0;
    }

    if (!options.TryGetValue("scenario", out var scenarioName) || !SeedScenarioNames.TryParse(scenarioName, out var scenario))
    {
        throw new ArgumentException($"--scenario must be one of: {string.Join(", ", SeedScenarioNames.All)}.");
    }

    return options.TryGetValue("api", out var api)
        ? await SeedViaApiAsync(scenarioName!, api, options.GetValueOrDefault("user"))
        : await PrintAsync(scenario, options);
}

static async Task<int> PrintAsync(SeedScenario scenario, Dictionary<string, string> options)
{
    var lastDay = options.TryGetValue("end", out var end)
        ? DateOnly.ParseExact(end, "yyyy-MM-dd", CultureInfo.InvariantCulture)
        : DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
    var seed = options.TryGetValue("seed", out var seedText)
        ? int.Parse(seedText, NumberStyles.Integer, CultureInfo.InvariantCulture)
        : ScenarioGenerator.DefaultSeed;

    var csv = SeedCsv.Format(ScenarioGenerator.Generate(scenario, lastDay, seed));
    var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(csv);

    if (options.TryGetValue("out", out var path))
    {
        await File.WriteAllBytesAsync(path, bytes);
    }
    else
    {
        await using var stdout = Console.OpenStandardOutput();
        await stdout.WriteAsync(bytes);
    }

    return 0;
}

static async Task<int> SeedViaApiAsync(string scenarioName, string api, string? user)
{
    if (!Uri.TryCreate(api, UriKind.Absolute, out var baseUri) || baseUri.Scheme is not ("http" or "https"))
    {
        throw new ArgumentException("--api must be an absolute http(s) URL.");
    }

    if (user is not null && !Guid.TryParse(user, out _))
    {
        throw new ArgumentException("--user must be a GUID.");
    }

    var query = $"scenario={Uri.EscapeDataString(scenarioName)}";
    if (user is not null)
    {
        query += $"&user={Uri.EscapeDataString(user)}";
    }

    using var client = new HttpClient { BaseAddress = baseUri, Timeout = TimeSpan.FromMinutes(5) };
    using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/dev/seed?{query}");
    request.Headers.Authorization = new AuthenticationHeaderValue("DevAuth");

    using var response = await client.SendAsync(request);
    var body = await response.Content.ReadAsStringAsync();
    Console.WriteLine(body);

    if (response.StatusCode == HttpStatusCode.NotFound)
    {
        await Console.Error.WriteLineAsync("404: the API is not running in the Development environment.");
    }

    return response.IsSuccessStatusCode ? 0 : 1;
}

static Dictionary<string, string> ParseOptions(string[] args)
{
    var options = new Dictionary<string, string>(StringComparer.Ordinal);
    for (var i = 0; i < args.Length; i++)
    {
        var arg = args[i];
        if (!arg.StartsWith("--", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Unexpected argument '{arg}'.");
        }

        var key = arg[2..];
        if (key == "list")
        {
            options[key] = string.Empty;
            continue;
        }

        if (i + 1 >= args.Length)
        {
            throw new ArgumentException($"Option --{key} needs a value.");
        }

        options[key] = args[++i];
    }

    return options;
}
