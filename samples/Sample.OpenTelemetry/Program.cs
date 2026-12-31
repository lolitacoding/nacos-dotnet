using Lolitacoding.Nacos;
using Lolitacoding.Nacos.AspNetCore;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Diagnostics;
using Lolitacoding.Nacos.Extensions.Configuration;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Lolitacoding.Nacos.Extensions.ServiceDiscovery;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole();

// Start telemetry before the Nacos hosted service connects and registers this gateway.
OpenTelemetryBuilder telemetry = builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(
        builder.Configuration["OTEL_SERVICE_NAME"] ?? "sample-gateway"))
    .WithTracing(tracing => tracing
        .AddSource(NacosDiagnostics.ActivitySourceName)
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddConsoleExporter())
    .WithMetrics(metrics => metrics
        .AddMeter(NacosDiagnostics.MeterName)
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddConsoleExporter((_, reader) =>
            reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = 10_000));

// Standard OTEL_EXPORTER_OTLP_* settings configure the optional collector export.
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    telemetry.UseOtlpExporter();
}

string serverAddress = builder.Configuration["Nacos:ServerAddress"] ?? "http://127.0.0.1:8848";
const string dataId = "sample-gateway.json";

builder.Services.AddNacos(options =>
{
    options.ServerAddresses = [serverAddress];
    options.Namespace = "public";
    options.Optional = true;
});

builder.AddNacosConfiguration(options =>
{
    options.Client.ServerAddresses = [serverAddress];
    options.Client.Namespace = "public";
    options.DataIds = [dataId];
    options.Client.Optional = true;
});

// Warm the direct /configuration read. Registration and discovery both request Naming.
builder.Services.AddNacosHostedService(NacosModules.Config);
builder.Services.AddNacosServiceRegistration(options =>
{
    options.ServiceName = "sample-gateway";
    options.HealthCheckPath = "/health";
});
builder.Services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Naming);
builder.Services.AddNacosServiceDiscovery();
builder.Services.AddHttpClient("sample-api", client => client.BaseAddress = new Uri("http+nacos://sample-api"))
    .AddServiceDiscovery();

WebApplication app = builder.Build();

app.MapGet("/", (IConfiguration configuration) => new
{
    service = "sample-gateway",
    greeting = configuration["App:Greeting"] ?? "(unset)",
});

// HttpClient instrumentation records the outbound call after service discovery resolves it.
app.MapGet("/api", async (IHttpClientFactory factory, CancellationToken ct) =>
{
    using HttpClient client = factory.CreateClient("sample-api");
    using HttpResponseMessage response = await client.GetAsync("/", ct);
    string content = await response.Content.ReadAsStringAsync(ct);
    return Results.Content(content, response.Content.Headers.ContentType?.ToString(),
        statusCode: (int)response.StatusCode);
});

// A direct read emits a ConfigQueryRequest span, including whether the request succeeded.
app.MapGet("/configuration", async (INacosConfigClient client, CancellationToken ct) =>
{
    NacosConfigResult result = await client.GetConfigAsync(
        new NacosConfigKey(dataId, NacosConstants.DefaultGroup), ct);
    return new { dataId, result.Exists, result.FromLocalCache, result.Content };
});

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
app.MapHealthChecks("/ready");

await app.RunAsync();
