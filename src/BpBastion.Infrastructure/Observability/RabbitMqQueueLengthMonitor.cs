using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BpBastion.Infrastructure.Messaging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BpBastion.Infrastructure.Observability;

/// <summary>
/// Polls the RabbitMQ management API for the lengths of the application's queues (spec 5.10) and publishes them to the
/// <c>bp_queue_length{queue}</c> gauge. Runs in the Worker only, so each queue has one emitter. The queue label is
/// restricted to the application's own queues and their <c>_error</c> queues: a bounded set. A failed poll clears the
/// snapshot (no data is better than stale data) and is logged once per outage, with the exception type only.
/// </summary>
internal sealed partial class RabbitMqQueueLengthMonitor(
    MessagingOptions messaging,
    TelemetryOptions telemetry,
    QueueLengthSnapshot snapshot,
    ILogger<RabbitMqQueueLengthMonitor> logger) : BackgroundService
{
    /// <summary>Request option that tells the HTTP client instrumentation not to trace the poll itself.</summary>
    public static readonly HttpRequestOptionsKey<bool> SuppressTracing = new("bp.suppress-tracing");

    private static readonly HashSet<string> Tracked = BuildTrackedQueues();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var rabbit = messaging.RabbitMq;
        var baseUri = new Uri($"http://{rabbit.Host}:{rabbit.ManagementPort}/");
        using var http = new HttpClient { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(5) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{rabbit.Username}:{rabbit.Password}")));

        var vhost = Uri.EscapeDataString(rabbit.VirtualHost);
        var path = $"api/queues/{vhost}?columns=name,messages&disable_stats=true&enable_queue_totals=true";
        var failing = false;

        using var timer = new PeriodicTimer(telemetry.QueuePollInterval);
        do
        {
            try
            {
                snapshot.Replace(await ReadAsync(http, path, stoppingToken));
                if (failing)
                {
                    failing = false;
                    LogRecovered(logger);
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException
                && !stoppingToken.IsCancellationRequested)
            {
                snapshot.Clear();
                if (!failing)
                {
                    failing = true;
                    LogUnavailable(logger, e.GetType().Name);
                }
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken cancellationToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private static async Task<IReadOnlyDictionary<string, long>> ReadAsync(HttpClient http, string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Options.Set(SuppressTracing, true);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);

        // A queue that does not exist yet holds nothing: report 0 for every tracked name, then fill in what the broker knows.
        var lengths = Tracked.ToDictionary(name => name, _ => 0L, StringComparer.Ordinal);
        foreach (var queue in document.RootElement.EnumerateArray())
        {
            var name = queue.GetProperty("name").GetString();
            if (name is not null && Tracked.Contains(name) && queue.TryGetProperty("messages", out var messages) && messages.TryGetInt64(out var count))
            {
                lengths[name] = count;
            }
        }

        return lengths;
    }

    private static HashSet<string> BuildTrackedQueues()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var queue in QueueNames.Replayable)
        {
            names.Add(queue);
            names.Add(queue + QueueNames.ErrorSuffix);
        }

        names.Add(QueueNames.Scheduler);
        return names;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "RabbitMQ management API is not reachable ({ExceptionType}); queue length metrics are paused.")]
    private static partial void LogUnavailable(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Information, Message = "RabbitMQ management API is reachable again; queue length metrics resumed.")]
    private static partial void LogRecovered(ILogger logger);
}
