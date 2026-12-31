# OpenTelemetry and service discovery sample

This .NET 11 gateway calls `Sample.AspNetCore` through Nacos and exports traces and metrics to the
console. Both processes register themselves, read live configuration and expose `/health` and
`/ready`.

## Run both services

Start Nacos 3.x with its HTTP and client gRPC ports reachable. The commands below use the default
`http://127.0.0.1:8848` address. Pass `--Nacos:ServerAddress=http://127.0.0.1:28848` to both commands
when using another HTTP port with the standard +1000 gRPC offset.

Run the API from the repository root in one terminal.

```sh
dotnet run --project samples/Sample.AspNetCore -- --urls=http://127.0.0.1:5051
```

Run the gateway in a second terminal.

```sh
dotnet run --project samples/Sample.OpenTelemetry -- --urls=http://127.0.0.1:5050
```

Check readiness, call the API through the gateway and read the gateway's configuration.

```sh
curl http://127.0.0.1:5050/ready
curl http://127.0.0.1:5051/ready
curl http://127.0.0.1:5050/api
curl http://127.0.0.1:5050/configuration
```

`/api` resolves `http+nacos://sample-api/` through the naming client. Its response contains the
API's `sample-api` service name and greeting. The API's port is discovered from Nacos.

## Change configuration

Publish the following JSON in namespace `public`, group `DEFAULT_GROUP`, with type `json`. Use
dataId `sample-api.json` for the API and `sample-gateway.json` for the gateway.

```json
{ "App": { "Greeting": "hello from Nacos" } }
```

Read `http://127.0.0.1:5050/` and `http://127.0.0.1:5050/api`, change the greetings in Nacos and
repeat the requests. Each process reads its updated `IConfiguration` values without restarting.
`/configuration` performs a direct configuration read and reports `fromLocalCache` so the source
of its result is visible.

## Read the telemetry

The gateway subscribes to the SDK's `NacosDiagnostics.ActivitySourceName` and
`NacosDiagnostics.MeterName`, both named `Lolitacoding.Nacos`. ASP.NET Core and HttpClient
instrumentation also capture incoming requests and downstream HTTP calls.

| Operation | Trace or metric to inspect |
| --- | --- |
| Connect and register the gateway | `Nacos.Client.Connect`, `InstanceRequest` in `nacos.request.type` |
| Read `/configuration` | `Nacos.Client.Request` with `nacos.request.type=ConfigQueryRequest` |
| Call `/api` | The incoming HTTP span, outgoing HttpClient span and Nacos subscription/query spans on first resolution |
| Publish a new greeting | Configuration query spans and `nacos.client.pushes` |
| Restart Nacos | Connection state changes, reconnect spans and `nacos.client.reconnects` |

Request spans carry `nacos.server.address` and `nacos.request.type`. Request counters use
`nacos.outcome` to distinguish success and error.
The console metric exporter runs every 10 seconds. Inspect `nacos.client.requests`,
`nacos.client.request.duration`, `nacos.client.pushes` and `nacos.client.connection.state.changes`.
The default resource service name is `sample-gateway` and `OTEL_SERVICE_NAME` overrides it.

Registration and discovery request Naming through the same hosted service. The gateway also
preconnects Config for `/configuration`. Each configuration provider has its own Config connection.
Both hosts allow an initial outage with `Optional = true`. Their `/ready` checks require only Naming
and return 503 while Naming is down, then 200 when it recovers. A Config outage alone leaves
readiness healthy and the provider keeps its last values. `/health` reports process liveness.

## Export to a collector

Set `OTEL_EXPORTER_OTLP_ENDPOINT` before starting the gateway to also export traces and metrics
through OTLP. The exporter accepts the standard `OTEL_EXPORTER_OTLP_PROTOCOL` and
`OTEL_EXPORTER_OTLP_HEADERS` environment variables. For example, a collector listening for
OTLP/gRPC can be selected in PowerShell.

```powershell
$env:OTEL_EXPORTER_OTLP_ENDPOINT = "http://localhost:4317"
$env:OTEL_EXPORTER_OTLP_PROTOCOL = "grpc"
dotnet run --project samples/Sample.OpenTelemetry -- --urls=http://127.0.0.1:5050
```

The OpenTelemetry packages are dependencies of this sample. The SDK exposes its activity source
and meter for applications to configure their own exporters.

## Aspire

The separate Aspire integration repository includes a Nacos AppHost example with container
orchestration, dynamically assigned ports, connection injection and readiness dependencies.
Follow its Nacos guide to run the corresponding hosted example.

[Aspire Nacos guide](https://github.com/lolitacoding/aspire/blob/main/docs/nacos.md)
