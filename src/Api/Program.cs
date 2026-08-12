using Kart.Notification.Api;
using Kart.Notification.Api.HealthChecks;
using Kart.Notification.Application;
using Kart.Notification.Infrastructure;
using Kart.Notification.Infrastructure.Observability;
using Kart.Shared.Configuration;
using Kart.Shared.ErrorHandling;
using Kart.Shared.Observability;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Trace;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// kart-conventions.md Configuration Management: GlobalConfig external-secrets-file bootstrap,
// shared across every service - never reimplemented per service. See appsettings.Local.json.example.
builder.AddKartGlobalConfig("kart-notification-service");

// kart-conventions.md Observability section: Serilog + OpenTelemetry SDK behind one DI call.
// Notification is on the STANDARD sampling tier (design-decisions.md's Observability decision) -
// not one of the four Order Saga 100%-trace-coverage services - so no extra sampler override.
builder.AddKartObservability("kart-notification-service");

// AddKartObservability's shared TracerProviderBuilder only subscribes "Npgsql" and
// "Kart.Shared.Messaging.RabbitMq" (ObservabilityExtensions.cs) — this service's own
// NotificationTelemetry.ActivitySource ("Kart.Notification", used by every consumer hosted
// service's manual RabbitMQ-consume span) was never added, so ActivitySource.StartActivity has
// had no listener and has always silently returned null here — every trace this service should
// have continued from an inbound RabbitMQ message has been dropped since that mechanism was
// built, never caught because nothing asserts on Activity.Current in this service's own tests.
// Found and fixed while verifying the User Registration, Login & Authentication Journey flow's
// end-to-end trace in Tempo/Loki.
builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddSource(NotificationTelemetry.ActivitySourceName));

// /health/live: process is up, no dependency check. /health/ready: this service's job depends on
// Postgres being reachable AND migrated (a connectable-but-unmigrated database, e.g. tonight's
// missing notification_attempts partitions, is not "ready").
builder.Services.AddHealthChecks()
    .AddCheck<NotificationDbHealthCheck>("notification-db", tags: ["ready"]);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// kart-conventions.md Error Handling section: the single global exception handler + ProblemDetails
// factory, wired once via the shared package - no local try/catch for translation anywhere in
// this service's handler/domain code, even though it has no public API to serve error responses
// to (this still guards any incidental exception surfaced through health checks/framework code).
builder.Services.AddKartErrorHandling();

var app = builder.Build();

await StartupConnectivityChecks.RunAsync(app);

app.UseKartErrorHandling();

// Per-HTTP-request Information log (method/path/status/elapsed) - free RED-style access log for
// the health/metrics endpoints this service does expose.
app.UseSerilogRequestLogging();

// Prometheus scrape target (observability-standards.md's mandatory /metrics).
app.MapPrometheusScrapingEndpoint();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

// No business endpoints are mapped - api-contract.yaml is deliberately empty. Every outcome this
// service produces is driven by the 7 consumer hosted services registered in AddInfrastructure.

app.Run();

// Exposed for WebApplicationFactory<Program> in IntegrationTests/ContractTests.
public partial class Program;
