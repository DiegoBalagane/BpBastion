using System.Text.Json;
using System.Text.Json.Serialization;
using BpBastion.Api.Dev;
using BpBastion.Api.Endpoints;
using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Application.Abstractions;
using BpBastion.Application.Analysis;
using BpBastion.Application.Measurements;
using BpBastion.Application.Statistics;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;
using BpBastion.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;

var builder = WebApplication.CreateBuilder(args);
var isDevelopment = builder.Environment.IsDevelopment();

builder.Services.AddInfrastructure(builder.Configuration);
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
builder.Services.AddScoped<IDomainEventListener<ReadingRecorded>>(sp => sp.GetRequiredService<AnalysisEventListener>());
builder.Services.AddScoped<IDomainEventListener<ReadingCorrected>>(sp => sp.GetRequiredService<AnalysisEventListener>());
builder.Services.AddScoped<IDomainEventListener<ReadingRemoved>>(sp => sp.GetRequiredService<AnalysisEventListener>());
builder.Services.AddScoped<ListAlertsHandler>();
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

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

var authentication = builder.Services.AddAuthentication(
    isDevelopment ? DevAuthenticationHandler.SchemeName : UnauthenticatedHandler.SchemeName);
if (isDevelopment)
{
    var devUserId = builder.Configuration.GetValue<Guid>("DevAuth:UserId");
    if (devUserId == Guid.Empty)
    {
        throw new InvalidOperationException("DevAuth:UserId must be set to a non-empty GUID in Development.");
    }

    authentication.AddScheme<DevAuthenticationOptions, DevAuthenticationHandler>(
        DevAuthenticationHandler.SchemeName,
        options => options.UserId = devUserId);
    builder.Services.AddOpenApi();
    builder.Services.AddScoped<DevSeedService>();
}
else
{
    authentication.AddScheme<AuthenticationSchemeOptions, UnauthenticatedHandler>(UnauthenticatedHandler.SchemeName, null);
}

// Every endpoint is protected unless it opts out; the caller must also carry a valid user id.
var authenticatedPolicy = new AuthorizationPolicyBuilder()
    .RequireAuthenticatedUser()
    .RequireAssertion(context => CurrentUser.TryGetUserId(context.User, out _))
    .Build();
builder.Services.AddAuthorizationBuilder()
    .SetDefaultPolicy(authenticatedPolicy)
    .SetFallbackPolicy(authenticatedPolicy);

builder.AddApiHardening();

var app = builder.Build();

if (isDevelopment)
{
    await app.Services.MigrateDatabaseAsync();
}
else
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseExceptionHandler();
app.UseSecurityHeaders();
app.UseStatusCodePages();
app.UseCors(ApiHardening.CorsPolicy);
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapMeasurementEndpoints();
app.MapStatsEndpoints();
app.MapAlertEndpoints();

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
