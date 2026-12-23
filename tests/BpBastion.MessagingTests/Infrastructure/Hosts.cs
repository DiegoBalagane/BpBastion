extern alias api;

using BpBastion.Application.Privacy;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using BpBastion.Application.Notifications;
using BpBastion.Infrastructure.Notifications;
using BpBastion.Infrastructure.Observability;
using BpBastion.MessagingTests.Support;
using BpBastion.Worker.Consumers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using Quartz.Impl.Matchers;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace BpBastion.MessagingTests.Infrastructure;

/// <summary>Every log event of both hosts: as the code wrote it, and as it left the redaction sink.</summary>
internal sealed class LogCapture
{
    public ConcurrentQueue<LogEvent> Raw { get; } = new();

    public ConcurrentQueue<LogEvent> Redacted { get; } = new();

    public void Register(IServiceCollection services) => services.AddSerilog((_, configuration) => configuration
        .MinimumLevel.Debug()
        .Enrich.With(new ActivityEnricher("test"))
        .WriteTo.Sink(new Sink(Raw))
        .WriteTo.Sink(new RedactingSink(new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(new Sink(Redacted)).CreateLogger())));

    private sealed class Sink(ConcurrentQueue<LogEvent> events) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => events.Enqueue(logEvent);
    }
}

/// <summary>The real SMTP sender with a switch in front of it, and the time of every attempt.</summary>
internal sealed class SendSwitch
{
    public volatile bool Failing;

    public ConcurrentQueue<(string To, string Subject, TimeSpan At)> Attempts { get; } = new();

    private readonly Stopwatch _watch = Stopwatch.StartNew();

    public INotificationSender Wrap(INotificationSender inner) => new Sender(this, inner);

    private sealed class Sender(SendSwitch owner, INotificationSender inner) : INotificationSender
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            owner.Attempts.Enqueue((message.ToAddress, message.Subject, owner._watch.Elapsed));
            return owner.Failing
                ? throw new NotificationDeliveryException("Test delivery failure.")
                : inner.SendAsync(message, cancellationToken);
        }
    }
}

internal sealed class HostSettings(Containers containers)
{
    public static readonly TimeSpan[] Redeliveries = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3)];

    public const int ImmediateRetries = 2;

    // Random per run: no key lives in the repository.
    public string SigningKey { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "bpbastion-mt-" + Guid.NewGuid().ToString("N"));

    public Containers Containers { get; } = containers;

    public void Apply(IWebHostBuilder builder)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:BpBastion"] = Containers.ConnectionString,
            ["Messaging:RabbitMq:Host"] = Containers.RabbitHost,
            ["Messaging:RabbitMq:Port"] = Containers.RabbitPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Messaging:RabbitMq:Username"] = Containers.RabbitUser,
            ["Messaging:RabbitMq:Password"] = Containers.RabbitPassword,
            ["Messaging:Retry:ImmediateRetries"] = ImmediateRetries.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Notifications:Smtp:Host"] = "127.0.0.1",
            ["Notifications:Smtp:Port"] = Containers.SmtpPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Jwt:Issuer"] = "bpbastion-tests",
            ["Jwt:Audience"] = "bpbastion-tests",
            ["Jwt:SigningKey"] = SigningKey,
            ["Reports:Storage:RootPath"] = StorageRoot,
            ["Hosting:RedirectToHttps"] = "false",
            ["Database:MigrateOnStartup"] = "false",
            ["Registration:Enabled"] = "true",
            ["App:PublicBaseUrl"] = "http://localhost",
            ["RateLimiting:Writes:PermitLimit"] = "100000",
            ["RateLimiting:Auth:PermitLimit"] = "100000",
            // Tests poll report and alert status far more often than a person does.
            ["RateLimiting:Reads:PermitLimit"] = "100000",
            ["Telemetry:Otlp:Endpoint"] = string.Empty,
        };
        for (var i = 0; i < Redeliveries.Length; i++)
        {
            settings[$"Messaging:Retry:RedeliveryIntervals:{i}"] = Redeliveries[i].ToString();
        }

        builder.UseEnvironment("Testing");
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }
    }
}

/// <summary>The real Api against the containers, bus outbox delivery included.</summary>
internal sealed class ApiHost(HostSettings settings, LogCapture logs) : WebApplicationFactory<api::Program>
{
    public const string Password = "correct-horse-battery-staple";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        settings.Apply(builder);
        builder.ConfigureTestServices(logs.Register);
    }

    public async Task<ApiUser> RegisterAsync(string displayName = "Messaging")
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });
        var email = $"mt-{Guid.NewGuid():N}@example.test";
        using var registered = await client.PostAsJsonAsync("/api/auth/register", new { email, displayName, password = Password, healthConsentVersion = HealthDataConsentPolicy.CurrentVersion });
        registered.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        await using (var scope = Services.CreateAsyncScope())
        {
            // Stands in for the confirmation link.
            var db = scope.ServiceProvider.GetRequiredService<BpBastion.Infrastructure.Persistence.BpDbContext>();
            await db.Users.Where(u => u.Email == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, true));
        }

        using var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        var refresh = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("bp_refresh=", StringComparison.Ordinal))
            .Split(';')[0]["bp_refresh=".Length..];
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new ApiUser(client, email, token, refresh);
    }
}

internal sealed record ApiUser(HttpClient Client, string Email, string AccessToken, string RefreshToken)
{
    /// <summary>A reading above the BR-7 limits, so it raises a critical alert.</summary>
    public async Task RecordCriticalReadingAsync(int systolic = 197, int diastolic = 113, string? note = null)
    {
        var date = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        using var response = await Client.PostAsJsonAsync(
            "/api/readings", new { date, slot = "morning", systolic, diastolic, pulse = 67, note });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }
}

/// <summary>The real Worker: its own Program, consumers, inbox/outbox and Quartz store. Only the SMTP sender is wrapped.</summary>
internal sealed class WorkerHost(HostSettings settings, LogCapture logs, SendSwitch? send = null, Action<IServiceCollection>? services = null)
    : WebApplicationFactory<SendReminderConsumer>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        settings.Apply(builder);
        builder.UseContentRoot(AppContext.BaseDirectory);
        builder.ConfigureTestServices(collection =>
        {
            logs.Register(collection);
            if (send is not null)
            {
                collection.AddSingleton(sp => send.Wrap(new SmtpNotificationSender(sp.GetRequiredService<NotificationOptions>())));
            }

            services?.Invoke(collection);
        });
    }

    /// <summary>Fires a Quartz job of the running Worker now and waits for that execution to succeed.</summary>
    public async Task RunJobAsync(JobKey job)
    {
        var scheduler = await Services.GetRequiredService<ISchedulerFactory>().GetScheduler();
        var listener = new Executed();
        scheduler.ListenerManager.AddJobListener(listener, KeyMatcher<JobKey>.KeyEquals(job));
        await scheduler.TriggerJob(job);
        await listener.Done.WaitAsync(Poll.DefaultDeadline);
    }

    /// <summary>Starts the host and waits until the bus is connected and its queues are declared.</summary>
    public async Task<WorkerHost> StartAsync()
    {
        using var client = CreateClient();
        await Poll.UntilAsync(
            async () =>
            {
                using var response = await client.GetAsync(new Uri("/health/ready", UriKind.Relative));
                return response.IsSuccessStatusCode;
            },
            "Worker ready");
        return this;
    }

    private sealed class Executed : IJobListener
    {
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Done => _done.Task;

        public string Name => "test-executed";

        public Task JobToBeExecuted(IJobExecutionContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task JobExecutionVetoed(IJobExecutionContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task JobWasExecuted(IJobExecutionContext context, JobExecutionException? jobException, CancellationToken cancellationToken = default)
        {
            if (jobException is null)
            {
                _done.TrySetResult();
            }
            else
            {
                _done.TrySetException(jobException);
            }

            return Task.CompletedTask;
        }
    }
}
