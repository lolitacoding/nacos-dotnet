# Benchmarks

Run from the repository root with the SDK pinned by `global.json`. The benchmark executable
references the current SDK project. Results are written beneath the ignored `artifacts/` directory.

## Load balancing

```sh
dotnet run --project benchmarks/Lolitacoding.Nacos.Benchmarks -c Release -- --filter '*LoadBalancerBenchmarks*' --job short --warmupCount 3 --iterationCount 8 --artifacts artifacts/benchmarks/micro
```

BenchmarkDotNet 0.15.8 measures round robin, weighted random and cluster-aware selection over
1, 32 and 256 instances with `MemoryDiagnoser`. Weights are 1 through the instance count, and
the local and remote clusters alternate. Each input list is allocated before measurement.

The entry point selects `InProcessEmitToolchain` through `--inProcess`. This version of
BenchmarkDotNet throws `GetRuntimeVersion not implemented for NotRecognized` when its default
external-process SDK validator encounters .NET 11. Record the in-process toolchain with every
result, keep other workloads idle, and compare runs made with the same configuration.

## Real-server operations

Use a dedicated Nacos 3.x instance with its HTTP and gRPC ports published 1000 ports apart. The
existing development Compose file can start one on 8848 and 9848.

```sh
docker compose -f tests/docker-compose.yml up -d nacos-3x
```

PowerShell

```powershell
$env:NACOS_BENCHMARK_SERVER = 'http://127.0.0.1:8848'
dotnet run --project benchmarks/Lolitacoding.Nacos.Benchmarks -c Release -- --server
```

Bash

```sh
NACOS_BENCHMARK_SERVER=http://127.0.0.1:8848 dotnet run --project benchmarks/Lolitacoding.Nacos.Benchmarks -c Release -- --server
```

| Environment variable | Default | Meaning |
| --- | --- | --- |
| `NACOS_BENCHMARK_SERVER` | Required | HTTP base address. The gRPC port is HTTP + 1000. |
| `NACOS_BENCHMARK_SECONDS` | `15` | Measurement duration per scenario and concurrency level. |
| `NACOS_BENCHMARK_CONCURRENCY` | `1,16` | Comma-separated positive worker counts. |
| `NACOS_BENCHMARK_PAYLOAD_BYTES` | `1024` | ASCII configuration payload size. |
| `NACOS_BENCHMARK_NAMESPACE` | `public` | Existing namespace used by every operation. |
| `NACOS_BENCHMARK_USERNAME` | Unset | User for an authenticated server. |
| `NACOS_BENCHMARK_PASSWORD` | Unset | Password for that user. |

Each scenario warms up for two seconds. Each worker waits for its current operation to finish
before starting another, giving a closed-loop load with up to the configured number of operations
in flight. The measurement stops scheduling new work at the deadline and drains in-flight work.
Elapsed time includes that drain. Latencies use `Stopwatch` from immediately before the call
through its completion, and percentiles use the nearest rank over all completed operations.

| Scenario | One operation |
| --- | --- |
| `ConfigReadNoSnapshot` | Read the unchanged configuration with configuration snapshots disabled. |
| `ConfigReadWithSnapshot` | Read the same value with snapshots enabled, including the SDK's snapshot write. |
| `ConfigConditionalRead` | Send the held MD5, receive the unchanged response and restore the matching disk snapshot. Requires Nacos 3.3 for the `304` path. |
| `ConfigPublish` | Publish alternating `a` and `b` payloads to a key assigned to the worker, snapshots disabled. |
| `NamingQuery32` | Query a service containing 32 healthy, enabled instances. Disk snapshots disabled. |
| `RegistrationCycle` | Register and then deregister one ephemeral instance. Each worker owns a separate service. |

The runner calls `ConnectAsync(ct)` on both reusable clients before warmup, explicitly connecting
Config and Naming on each. This keeps initial handshakes outside the timed operations under
0.3.0's on-demand connection model. Remote reads must return the expected
payload or all 32 instances with `FromLocalCache=false`. Every exception fails the run. A
registration cycle measures the two acknowledged requests, and configuration publishing measures
the acknowledged publish. Cluster-wide visibility can converge after those acknowledgements.

Keys and services carry a unique run ID in group `NACOS_BENCHMARKS`. Cleanup removes the
configurations and deregisters the instances, including after Ctrl+C. Each run uses its own
temporary snapshot directory and deletes it after disposing the clients. A completed run prints
`PASS` and the JSON report path. The JSON contains operation counts, actual duration, throughput,
mean, p50, p95, p99 and maximum latency, plus the runtime and input parameters.

Record the SDK commit, server image and digest, CPU, RAM, Docker limits, authentication, network
topology and JVM settings alongside a shared report. Server-operation latency includes SDK,
transport, server processing and any enabled snapshot I/O. The closed-loop results describe this
load and environment.

The [recorded baseline](../docs/performance.md) includes the measured environment and results.
