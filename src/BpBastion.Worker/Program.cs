using BpBastion.Infrastructure;
using BpBastion.Infrastructure.Analysis;
using BpBastion.Infrastructure.Identity;
using BpBastion.Infrastructure.Messaging;
using BpBastion.Infrastructure.Notifications;
using BpBastion.Infrastructure.Observability;
using BpBastion.Infrastructure.Reminders;
using BpBastion.Infrastructure.Reports;
using BpBastion.Infrastructure.Reports.Storage;
using BpBastion.Infrastructure.Retention;
using BpBastion.Worker;
using BpBastion.Worker.Consumers;
using BpBastion.Worker.Consumers.Reports;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Quartz;

// Generic Host (WebApplication only for the health endpoints) running the MassTransit consumers, the consumer
// inbox/outbox and the Quartz message scheduler that backs delayed redelivery (ADR 0018, ADR 0020).
var builder = WebApplication.CreateSlimBuilder(args);

// Observability (spec 5.10, ADR 0028). The Worker is the single emitter of the queue-length gauge.
const string serviceName = "bpbastion-worker";
builder.AddBpLogging(serviceName);
builder.Services.AddBpTelemetry(builder.Configuration, builder.Environment, serviceName, pollQueueLengths: true);

builder.Services.AddPersistence(builder.Configuration);
builder.Services.AddNotifications(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddReminders(builder.Configuration);
builder.Services.AddAccountEmails(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddMlAnalysis(builder.Configuration);
var mlBatch = builder.Configuration.GetSection(MlBatchOptions.SectionName).Get<MlBatchOptions>() ?? new MlBatchOptions();
var retention = builder.Services.AddRetention(builder.Configuration);
var connectionString = builder.Configuration.GetConnectionString(DependencyInjection.ConnectionStringName)
    ?? throw new InvalidOperationException($"Connection string '{DependencyInjection.ConnectionStringName}' is not configured.");

// Persistent (SQL Server) job store: a scheduled redelivery has already been taken off RabbitMQ, so an in-memory
// store would lose it on restart. Tables live in schema "quartz" (migration MessagingInfrastructure).
builder.Services.AddQuartz(q =>
{
    q.SchedulerName = "bpbastion-scheduler";
    q.SchedulerId = "AUTO";
    q.UsePersistentStore(store =>
    {
        store.UseProperties = true;
        store.PerformSchemaValidation = true;
        store.UseSqlServer(sql =>
        {
            sql.ConnectionString = connectionString;
            sql.TablePrefix = "[quartz].QRTZ_";
        });
        store.UseSystemTextJsonSerializer();
        store.UseClustering();
    });

    // Slot reminders (spec 5.4.C, ADR 0024): every minute, on the minute. Misfire = DoNothing: the scan is a state-based
    // evaluation ("overdue now and not reminded"), so one run after downtime covers everything the missed runs would
    // have found; replaying each missed minute would only repeat the same query.
    q.AddJob<MissingSlotReminderJob>(j => j.WithIdentity(MissingSlotReminderJob.Key).StoreDurably());
    q.AddTrigger(t => t
        .WithIdentity("missing-slot-reminders-every-minute", "reminders")
        .ForJob(MissingSlotReminderJob.Key)
        .WithCronSchedule("0 * * ? * *", c => c.WithMisfireHandlingInstructionDoNothing()));

    // Nightly ML.NET batch (spec 5.4.D, ADR 0025): once a day at Analysis:Ml:Batch:HourUtc (UTC). A missed run (Worker down
    // at that hour) is fired once on start-up: the analysis is idempotent, so a late run is safe.
    q.AddJob<MlAnalysisBatchJob>(j => j.WithIdentity(MlAnalysisBatchJob.Key).StoreDurably());
    q.AddTrigger(t => t
        .WithIdentity("ml-analysis-nightly", "analysis")
        .ForJob(MlAnalysisBatchJob.Key)
        .WithCronSchedule(
            $"0 0 {mlBatch.HourUtc} * * ?",
            c => c.InTimeZone(TimeZoneInfo.Utc).WithMisfireHandlingInstructionFireAndProceed()));

    // Retention (ADR 0038): once a day; a missed run is fired once on start-up, deleting late is harmless.
    q.AddJob<RetentionJob>(j => j.WithIdentity(RetentionJob.Key).StoreDurably());
    q.AddTrigger(t => t
        .WithIdentity("retention-daily", "retention")
        .ForJob(RetentionJob.Key)
        .WithCronSchedule(
            $"0 30 {retention.HourUtc} * * ?",
            c => c.InTimeZone(TimeZoneInfo.Utc).WithMisfireHandlingInstructionFireAndProceed()));
});
builder.Services.AddQuartzHostedService(o => o.WaitForJobsToComplete = true);

// Doctor report saga (spec 5.4.B, ADR 0022) and its three steps (ADR 0023): data collector, PDF renderer, e-mail sender.
builder.Services.AddSingleton(ReportOptions.Load(builder.Configuration));
builder.Services.AddReportSteps(builder.Configuration, builder.Environment.IsDevelopment());

builder.Services.AddBpMessaging(
    builder.Configuration,
    MessagingRole.Consumer,
    (x, _) =>
    {
        x.AddReportSaga();
        x.AddConsumer<CollectReportDataConsumer, CollectReportDataConsumerDefinition>();
        x.AddConsumer<RenderReportPdfConsumer, RenderReportPdfConsumerDefinition>();
        x.AddConsumer<SendReportEmailConsumer, SendReportEmailConsumerDefinition>();

        x.AddPublishMessageScheduler();
        x.AddQuartzConsumers(o =>
        {
            o.QueueName = QueueNames.Scheduler;
            o.PrefetchCount = 32;
            o.ConcurrentMessageLimit = 8;
        });
        x.AddConsumer<SendAlertNotificationConsumer, SendAlertNotificationConsumerDefinition>();
        x.AddConsumer<SendCriticalAlertNotificationConsumer, SendCriticalAlertNotificationConsumerDefinition>();
        x.AddConsumer<SendReminderConsumer, SendReminderConsumerDefinition>();
        x.AddConsumer<SendAccountEmailConsumer, SendAccountEmailConsumerDefinition>();
        x.AddConsumer<RunMlAnalysisConsumer, RunMlAnalysisConsumerDefinition>();
    },
    (_, cfg) => cfg.UsePublishMessageScheduler(),
    busOutbox: true); // the reminder job publishes from outside a consumer, into the same transaction as ReminderSent

builder.Services.AddBpHealthChecks();

var app = builder.Build();

// Liveness: the process answers. Readiness: SQL Server, RabbitMQ (and MassTransit's bus check), report storage write.
app.MapBpHealthEndpoints(app.Environment.IsDevelopment());

await app.RunAsync();
