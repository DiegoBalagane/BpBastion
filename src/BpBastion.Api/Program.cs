using System.Text.Json;
using System.Text.Json.Serialization;
using BpBastion.Api;
using BpBastion.Api.Dev;
using BpBastion.Api.Endpoints;
using BpBastion.Api.Http;
using BpBastion.Api.Security;
#if BP_SINGLE_PROCESS
using BpBastion.Api.SingleProcess;
#endif
using BpBastion.Application.Abstractions;
using BpBastion.Application.Analysis;
using BpBastion.Application.Measurements;
using BpBastion.Application.Privacy;
using BpBastion.Application.Reports;
using BpBastion.Application.Settings;
using BpBastion.Application.Statistics;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;
using BpBastion.Infrastructure;
using BpBastion.Infrastructure.Analysis;
using BpBastion.Infrastructure.Messaging;
using BpBastion.Infrastructure.Observability;
using BpBastion.Infrastructure.Reports;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;

// Operator commands (ADR 0040) run instead of the web server.
if (args is [AdminCli.Verb, ..])
{
    Environment.ExitCode = await AdminCli.RunAsync(args);
    return;
}

// Deploy step (ADR 0041): migrate with a login that may change the schema, then exit.
if (args is [MigrateCli.Verb])
{
    await MigrateCli.RunAsync();
    return;
}

var builder = WebApplication.CreateBuilder(args);
var isDevelopment = builder.Environment.IsDevelopment();

// Observability (spec 5.10, ADR 0028): Serilog with redaction, OpenTelemetry traces and metrics, readiness checks.
const string serviceName = "bpbastion-api";
builder.AddBpLogging(serviceName);
builder.Services.AddBpTelemetry(builder.Configuration, builder.Environment, serviceName);
#if BP_SINGLE_PROCESS
builder.ConfigureSingleProcess();
#else
builder.Services.AddBpHealthChecks();
#endif

builder.Services.AddInfrastructure(builder.Configuration);

// Bus outbox (ADR 0018): integration events are written with the aggregate and relayed to RabbitMQ after commit.
#if BP_SINGLE_PROCESS
builder.AddSingleProcess(); // consumers and jobs run here, over the in-memory bus (ADR 0044)
#else
builder.Services.AddBpMessaging(builder.Configuration, MessagingRole.Publisher);
#endif
builder.Services.AddDeadLetterReplay();
builder.Services.AddScoped<RecordReadingHandler>();
builder.Services.AddScoped<CorrectReadingHandler>();
builder.Services.AddScoped<RemoveReadingHandler>();
builder.Services.AddScoped<GetDayHandler>();

var maxRangeDays = builder.Configuration.GetValue("Stats:MaxRangeDays", StatsLimits.DefaultMaxRangeDays);
if (maxRangeDays < 1)
{
    throw new InvalidOperationException("Stats:MaxRangeDays must be at least 1.");
}

builder.Services.AddSingleton(new StatsLimits(maxRangeDays));
builder.Services.AddScoped<GetHistoryHandler>();
builder.Services.AddScoped<GetStatsSummaryHandler>();
builder.Services.AddScoped<GetVariabilityHandler>();

// Analysis (spec 3.3, 5.4.A step 3): detector parameters come from the "Analysis" section with code defaults.
var analysisOptions = builder.Configuration.GetSection(AnalysisOptions.SectionName).Get<AnalysisOptions>() ?? new AnalysisOptions();
var analysisErrors = analysisOptions.Validate();
if (analysisErrors.Count > 0)
{
    throw new InvalidOperationException(string.Join(' ', analysisErrors));
}

builder.Services.AddSingleton(analysisOptions);
builder.Services.AddSingleton<IAnomalyDetector, CriticalThresholdDetector>();
builder.Services.AddSingleton<IAnomalyDetector>(new ElevatedStreakDetector(analysisOptions.ElevatedStreak));
builder.Services.AddSingleton<IAnomalyDetector>(new JumpVsBaselineDetector(analysisOptions.JumpVsBaseline));
builder.Services.AddScoped<AnalysisService>();
builder.Services.AddScoped<AnalysisGate>();
builder.Services.AddScoped<RunAnalysisHandler>();
builder.Services.AddScoped<AnalysisEventListener>();
builder.Services.AddScoped<RequestMlAnalysisHandler>();
builder.Services.AddMlAnalysisRequests();
builder.Services.AddScoped<IDomainEventListener<ReadingRecorded>>(sp => sp.GetRequiredService<AnalysisEventListener>());
builder.Services.AddScoped<IDomainEventListener<ReadingCorrected>>(sp => sp.GetRequiredService<AnalysisEventListener>());
builder.Services.AddScoped<IDomainEventListener<ReadingRemoved>>(sp => sp.GetRequiredService<AnalysisEventListener>());
// Doctor report (spec 5.4.B): the Api inserts the saga row and the command; the Worker runs the saga (ADR 0022).
builder.Services.AddSingleton(new ReportLimits(ReportOptions.Load(builder.Configuration).MaxRangeDays));
builder.Services.AddScoped<RequestReportHandler>();
builder.Services.AddScoped<GetReportStatusHandler>();
builder.Services.AddScoped<ListReportsHandler>();
builder.Services.AddScoped<DownloadReportHandler>();
builder.Services.AddReportStorage(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddScoped<ListAlertsHandler>();
builder.Services.AddScoped<GetDetectorComparisonHandler>();
builder.Services.AddScoped<AcknowledgeAlertHandler>();

// Strict binding: unknown or missing members, nulls for non-nullable members, numbers as strings and enum
// integers are all rejected as 400 instead of being coerced.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    var json = options.SerializerOptions;
    json.PropertyNameCaseInsensitive = false;
    json.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    json.NumberHandling = JsonNumberHandling.Strict;
    json.RespectNullableAnnotations = true;
    json.RespectRequiredConstructorParameters = true;
    json.AllowTrailingCommas = false;
    json.ReadCommentHandling = JsonCommentHandling.Disallow;
    json.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
    json.Converters.Add(new ReadingIdJsonConverter());
});

// Bad requests surface as exceptions so that GlobalExceptionHandler shapes every error response.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

// A body over the Kestrel limit is answered by the framework (status only, not through the exception handler), so the
// stable code of ADR 0005 is added where that problem document is written.
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context => Problems.Complete(context.ProblemDetails));
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.AddBpAuthentication();
builder.Services.AddSingleton(RegistrationOptions.Load(builder.Configuration, isDevelopment));
builder.Services.AddSingleton(DemoOptions.Load(builder.Configuration));
if (isDevelopment)
{
    builder.Services.AddOpenApi();
    builder.Services.AddScoped<DevSeedService>();
}

builder.Services.AddScoped<GetSettingsHandler>();
builder.Services.AddScoped<UpdateSettingsHandler>();
builder.Services.AddScoped<DeleteAccountHandler>();

builder.AddApiHardening();

// Packaging (S12, ADR 0029): the container stack runs the Production environment behind an HTTP reverse proxy, so these
// switches are explicit configuration instead of being tied to the environment name.
var migrateOnStartup = builder.Configuration.GetValue("Database:MigrateOnStartup", isDevelopment);
var redirectToHttps = builder.Configuration.GetValue("Hosting:RedirectToHttps", !isDevelopment);
var trustedProxyNetwork = builder.Configuration["ForwardedHeaders:TrustedNetwork"];
if (!string.IsNullOrWhiteSpace(trustedProxyNetwork))
{
    // Only the named network may set X-Forwarded-*; otherwise the per-IP rate limits would see the proxy's address.
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(trustedProxyNetwork));
        options.ForwardLimit = 1;
    });
}

var app = builder.Build();

if (!string.IsNullOrWhiteSpace(trustedProxyNetwork))
{
    app.UseForwardedHeaders();
}

if (migrateOnStartup)
{
    await app.Services.MigrateDatabaseAsync();
}

if (redirectToHttps)
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseBpRequestLogging();
app.UseExceptionHandler();
#if BP_SINGLE_PROCESS
app.UseSpaHeaders(); // before UseSecurityHeaders, so that it has the last word for the web app's own files
#endif
app.UseSecurityHeaders();
#if BP_SINGLE_PROCESS
app.UseSpaFiles();
#endif
app.UseStatusCodePages();
app.UseCors(ApiHardening.CorsPolicy);
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapBpHealthEndpoints(isDevelopment);
app.MapMeasurementEndpoints();
app.MapStatsEndpoints();
app.MapAlertEndpoints();
app.MapAnalysisEndpoints();
app.MapReportEndpoints();
app.MapAuthEndpoints();
app.MapSettingsEndpoints();
app.MapMeEndpoints();
app.MapMfaEndpoints();
app.MapAdminMessagingEndpoints();
#if BP_SINGLE_PROCESS
app.MapSpaFallback();
#endif

if (isDevelopment)
{
    app.MapOpenApi().AllowAnonymous();
    app.MapDevEndpoints();
}
else
{
    app.MapDevEndpointsAbsent();
}

await app.RunAsync();
