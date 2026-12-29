using System.Text.Json.Serialization;

namespace Lolitacoding.Nacos.Benchmarks;

internal sealed record ServerBenchmarkReport(
    DateTimeOffset MeasuredAtUtc,
    string Runtime,
    string OperatingSystem,
    string Architecture,
    int ProcessorCount,
    string Server,
    int PayloadBytes,
    int NamingInstances,
    int MeasurementSeconds,
    int WarmupSeconds,
    IReadOnlyList<ServerBenchmarkResult> Results);

internal sealed record ServerBenchmarkResult(
    string Scenario,
    int Concurrency,
    int Operations,
    double ElapsedSeconds,
    double OperationsPerSecond,
    double MeanMilliseconds,
    double P50Milliseconds,
    double P95Milliseconds,
    double P99Milliseconds,
    double MaxMilliseconds);

[JsonSerializable(typeof(ServerBenchmarkReport))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class BenchmarkJsonContext : JsonSerializerContext;
