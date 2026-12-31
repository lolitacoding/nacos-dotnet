# Performance baseline

## 2026-12-29 environment

The SDK and benchmark source are recorded at `0e48ad1`, including the Naming corrections in
`74792d8`. Build in Release and run the commands from the benchmark guide.

[Benchmark commands and measurement definitions](../benchmarks/README.md)

| Component | Measured environment |
| --- | --- |
| Host | Intel Core i5-14600KF, 14 physical / 20 logical cores, 31.8 GiB RAM |
| OS | Windows 11, build 26300.10253, x64 |
| .NET | SDK 11.0.101, runtime 11.0.1, Workstation concurrent GC |
| Server | `nacos/nacos-server:v3.3.0`, standalone, embedded storage, auth disabled |
| Server image ID | `sha256:bf18e41d09efd4e72edc46b010d42dca49f776421413cb2637be1fff0d6ef90f` |
| Docker | Docker Desktop, WSL2 kernel 6.18.58.1, 20 CPUs, 15.5 GiB available, no per-container CPU or memory limit |
| JVM | `JVM_XMS=384m`, `JVM_XMX=512m`, `JVM_XMN=128m` |
| Network | Windows client to the local Linux container through `127.0.0.1:28848`, gRPC on 29848, plaintext |
| Inputs | 1,024 ASCII bytes per configuration, 32 healthy/enabled naming instances |

## Real-server calls

Every row uses a two-second warmup followed by a 15-second measurement. Worker counts are
1 and 16, each using reusable connected clients. A worker issues its next operation after the
current one completes. The runner includes in-flight completion in elapsed time, retains every
completed latency, and fails on an exception or a read served by outage fallback. All 12 rows
completed successfully, and cleanup completed before the report was written.

The runner calls `ConnectAsync(ct)` on each client before warmup. In 0.3.0 that explicit call
still preconnects Config and Naming. The figures below describe the recorded commit's warm
operations. First-use connection latency and host startup are outside the measurement window.

| Scenario | Workers | Operations | Operations/s | Mean ms | p50 ms | p95 ms | p99 ms | Max ms |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Config read, snapshots disabled | 1 | 35,718 | 2,381.19 | 0.420 | 0.392 | 0.607 | 0.796 | 11.697 |
| Config read, snapshots enabled | 1 | 9,472 | 631.45 | 1.584 | 1.434 | 2.393 | 3.537 | 15.527 |
| Conditional config read | 1 | 23,043 | 1,536.17 | 0.651 | 0.631 | 0.818 | 1.004 | 4.542 |
| Config publish | 1 | 5,046 | 336.34 | 2.973 | 2.784 | 3.932 | 5.736 | 18.745 |
| Naming query, 32 instances | 1 | 28,625 | 1,908.27 | 0.524 | 0.511 | 0.619 | 0.751 | 5.295 |
| Register + deregister cycle | 1 | 19,265 | 1,284.29 | 0.779 | 0.759 | 0.922 | 1.112 | 5.107 |
| Config read, snapshots disabled | 16 | 217,006 | 14,466.27 | 1.106 | 0.767 | 3.248 | 8.771 | 18.393 |
| Config read, snapshots enabled | 16 | 48,401 | 3,226.22 | 4.959 | 4.577 | 7.446 | 9.102 | 21.937 |
| Conditional config read | 16 | 151,051 | 10,069.47 | 1.589 | 1.541 | 2.314 | 3.427 | 32.596 |
| Config publish | 16 | 23,965 | 1,597.32 | 10.016 | 7.718 | 26.169 | 50.241 | 101.605 |
| Naming query, 32 instances | 16 | 152,197 | 10,145.77 | 1.577 | 1.301 | 2.869 | 5.802 | 14.863 |
| Register + deregister cycle | 16 | 121,818 | 8,119.91 | 1.970 | 1.413 | 7.530 | 9.669 | 34.124 |

Configuration publishing alternates two values on a key per worker. Each registration cycle
contains two acknowledged requests against a separate service per worker. Naming queries disable
disk snapshots while retaining the SDK's in-memory failover bookkeeping. Snapshot-enabled reads
include the SDK's file write, and conditional reads include reading and validating the held file.
The 1 KiB payload and local network make snapshot I/O a visible part of this workload.

[Full server report](../benchmarks/results/2026-12-29-server.json)

## Load balancing

BenchmarkDotNet 0.15.8, `ShortRun`, `InProcessEmitToolchain`, one launch, three warmup iterations
and eight measurement iterations with the default outlier policy. Inputs and strategies are
created before measurement. Each candidate is healthy and enabled, with weights 1 through the
instance count and alternating local/remote clusters.

The toolchain setting is required by BenchmarkDotNet 0.15.8's .NET 11 SDK recognition limit.
The benchmark entry point sets it automatically.

| Strategy | Instances | Mean ns | Error ns | Allocated bytes/op |
| --- | --- | --- | --- | --- |
| Round robin | 1 | 7.890 | 0.0137 | 0 |
| Weighted random | 1 | 1.694 | 0.0243 | 0 |
| Cluster aware | 1 | 32.118 | 0.9718 | 168 |
| Round robin | 32 | 7.935 | 0.1326 | 0 |
| Weighted random | 32 | 261.143 | 3.9243 | 96 |
| Cluster aware | 32 | 202.492 | 1.2717 | 288 |
| Round robin | 256 | 7.895 | 0.0324 | 0 |
| Weighted random | 256 | 1,635.101 | 15.0730 | 96 |
| Cluster aware | 256 | 590.162 | 7.0599 | 1,184 |

`Error` is half the 99.9% confidence interval. The measured weighted path allocates while
enumerating the interface-typed instance list. Cluster-aware selection creates a list for
the preferred cluster. These allocations and their scaling are part of the recorded baseline.

[BenchmarkDotNet CSV](../benchmarks/results/2026-12-29-load-balancers.csv)

## Reading the baseline

The server figures include client work, local transport, Nacos processing and the configured
snapshot behavior. They describe a single-server closed-loop workload with the recorded inputs.
Longer runs, different payloads, authentication, remote networks and additional worker counts
can change the throughput and tail latency. Keep those parameters with future comparisons.

The six-hour release soak used a 750 ms pause after each batch of 128 iterations and completed
2,737,024 iterations. Its resource-stability samples are recorded with the release validation.

[Release validation](../PLAN.md#010-发布验证记录)

## 0.3.0 local package measurements

On 2026-12-30, a local Release pack with .NET SDK 11.0.101 used
`ContinuousIntegrationBuild=true` and `MinVerVersionOverride=0.3.0`. Sizes are the compressed
archive lengths in bytes. The dependency count is the number of `dependency` elements in
each package's `net11.0` nuspec group, including centrally pinned transitive dependencies.
Several packages list the same dependencies, so these counts overlap.

| Package | `.nupkg` bytes | `.snupkg` bytes | Nuspec dependencies |
| --- | ---: | ---: | ---: |
| `Lolitacoding.Nacos` | 727,069 | 500,649 | 10 |
| `Lolitacoding.Nacos.Extensions.Configuration` | 99,551 | 17,017 | 12 |
| `Lolitacoding.Nacos.Extensions.ServiceDiscovery` | 86,474 | 14,059 | 13 |
| `Lolitacoding.Nacos.AspNetCore` | 88,015 | 17,890 | 4 |

All four single-reference consumers restored, built and ran with the local packages.
[Package verification procedure](releasing.md#package-verification)

Steady-state gRPC connection counts depend on the active modules. Resolving the DI client
opens zero connections. Using Config alone opens one, and preconnecting Config and Naming
opens two. Each bootstrap configuration source owns an additional Config connection.
[Client lifecycle and bootstrap settings](configuration.md)
