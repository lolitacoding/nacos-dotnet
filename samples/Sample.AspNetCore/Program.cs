using Lolitacoding.Nacos;
using Lolitacoding.Nacos.AspNetCore;
using Lolitacoding.Nacos.Extensions.Configuration;
using Lolitacoding.Nacos.Extensions.DependencyInjection;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Log to the console only; the sample is meant to be run interactively.
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole();

string serverAddress =
    builder.Configuration["Nacos:ServerAddress"]
    ?? "http://127.0.0.1:8848";

// 1. Nacos clients for programmatic config and naming access.
builder.Services.AddNacos(options =>
{
    options.ServerAddresses = [serverAddress];
    options.Namespace = "public";
    // Start even when Nacos is unreachable, so the sample can be run before the server is up.
    options.Optional = true;
});

// 2. Pull application settings from Nacos, with hot reload. The host overload connects the
//    source's diagnostics to the logging configured above, so a change is visible without any
//    extra wiring.
builder.AddNacosConfiguration(options =>
{
    options.Client.ServerAddresses = [serverAddress];
    options.Client.Namespace = "public";
    options.DataIds = ["sample-api.json"];
    options.Client.Optional = true;
});

// 3. Register this process as a Nacos instance for the lifetime of the application.
//    The address is inferred from the bound server addresses unless overridden here.
builder.Services.AddNacosServiceRegistration(options =>
{
    options.ServiceName = "sample-api";
    options.GroupName = "DEFAULT_GROUP";
    // options.Ip = "10.0.0.5";
    // options.Port = 8080;
});

// Web registration requests Naming at startup. Readiness observes that connection.
builder.Services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Naming);

WebApplication app = builder.Build();

app.MapGet("/", (IConfiguration configuration) => new
{
    service = "sample-api",
    greeting = configuration["App:Greeting"] ?? "(unset)",
    source = "nacos",
});

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
app.MapHealthChecks("/ready");

await app.RunAsync();
