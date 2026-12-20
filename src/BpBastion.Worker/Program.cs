using BpBastion.Infrastructure;
using BpBastion.Infrastructure.Messaging;
using BpBastion.Infrastructure.Notifications;
using BpBastion.Worker.Consumers;
using BpBastion.Worker.Health;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Quartz;

// Generic Host (WebApplication only for the health endpoints) running the MassTransit consumers, the consumer
// inbox/outbox and the Quartz message scheduler that backs delayed redelivery (ADR 0018, ADR 0020).
var builder = WebApplication.CreateSlimBuilder(args);

builder.Services.AddPersistence(builder.Configuration);
builder.Services.AddNotifications(builder.Configuration, builder.Environment.IsDevelopment());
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
});
builder.Services.AddQuartzHostedService(o => o.WaitForJobsToComplete = true);

builder.Services.AddBpMessaging(
    builder.Configuration,
    MessagingRole.Consumer,
    (x, _) =>
    {
        x.AddPublishMessageScheduler();
        x.AddQuartzConsumers(o =>
        {
            o.QueueName = QueueNames.Scheduler;
            o.PrefetchCount = 32;
            o.ConcurrentMessageLimit = 8;
        });
        x.AddConsumer<SendAlertNotificationConsumer, SendAlertNotificationConsumerDefinition>();
        x.AddConsumer<SendCriticalAlertNotificationConsumer, SendCriticalAlertNotificationConsumerDefinition>();
    },
    (_, cfg) => cfg.UsePublishMessageScheduler());

builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);

var app = builder.Build();

// Liveness: the process answers. Readiness: database reachable and the bus connected (MassTransit's "ready" check).
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

await app.RunAsync();
