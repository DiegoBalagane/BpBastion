using BpBastion.Infrastructure;
using BpBastion.Infrastructure.Messaging;
using BpBastion.Infrastructure.Observability;
using BpBastion.Worker;
using MassTransit;
using Microsoft.AspNetCore.Builder;

// Generic Host (WebApplication only for the health endpoints) running the MassTransit consumers, the consumer
// inbox/outbox and the Quartz message scheduler that backs delayed redelivery (ADR 0018, ADR 0020).
var builder = WebApplication.CreateSlimBuilder(args);

// Observability (spec 5.10, ADR 0028). The Worker is the single emitter of the queue-length gauge.
const string serviceName = "bpbastion-worker";
builder.AddBpLogging(serviceName);
builder.Services.AddBpTelemetry(builder.Configuration, builder.Environment, serviceName, pollQueueLengths: true);

builder.Services.AddPersistence(builder.Configuration);
builder.AddBpBackground(includeMl: true);

builder.Services.AddBpMessaging(
    builder.Configuration,
    MessagingRole.Consumer,
    (x, _) => x.AddBpConsumers(includeMl: true),
    (_, cfg) => cfg.UsePublishMessageScheduler(),
    busOutbox: true); // the reminder job publishes from outside a consumer, into the same transaction as ReminderSent

builder.Services.AddBpHealthChecks();

var app = builder.Build();

// Liveness: the process answers. Readiness: SQL Server, RabbitMQ (and MassTransit's bus check), report storage write.
app.MapBpHealthEndpoints(app.Environment.IsDevelopment());

await app.RunAsync();
