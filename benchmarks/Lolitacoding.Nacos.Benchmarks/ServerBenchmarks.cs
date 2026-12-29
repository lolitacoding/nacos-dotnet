using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Naming;

namespace Lolitacoding.Nacos.Benchmarks;

internal static class ServerBenchmarks
{
    private const string Group = "NACOS_BENCHMARKS";
    private const int NamingInstances = 32;
    private const int WarmupSeconds = 2;

    public static async Task RunAsync(CancellationToken ct = default)
    {
        string server = Environment.GetEnvironmentVariable("NACOS_BENCHMARK_SERVER")
            ?? throw new InvalidOperationException("Set NACOS_BENCHMARK_SERVER to the benchmark server's HTTP address.");
        int seconds = PositiveInteger("NACOS_BENCHMARK_SECONDS", "15");
        int payloadBytes = PositiveInteger("NACOS_BENCHMARK_PAYLOAD_BYTES", "1024");
        int[] concurrencyLevels = (Environment.GetEnvironmentVariable("NACOS_BENCHMARK_CONCURRENCY") ?? "1,16")
            .Split(',').Select(value => PositiveIntegerValue(value)).Distinct().ToArray();
        string runId = Guid.NewGuid().ToString("N");
        string cacheDirectory = Path.Combine(Path.GetTempPath(), "nacos-benchmark-" + runId);

        IReadOnlyList<ServerBenchmarkResult> results;
        try
        {
            results = await RunScenariosAsync(server, runId, cacheDirectory, payloadBytes, seconds, concurrencyLevels, ct);
        }
        finally
        {
            if (Directory.Exists(cacheDirectory))
            {
                Directory.Delete(cacheDirectory, recursive: true);
            }
        }

        var report = new ServerBenchmarkReport(
            TimeProvider.System.GetUtcNow(), RuntimeInformation.FrameworkDescription,
            RuntimeInformation.OSDescription, RuntimeInformation.ProcessArchitecture.ToString(),
            Environment.ProcessorCount, server, payloadBytes, NamingInstances, seconds, WarmupSeconds, results);
        string outputDirectory = Path.Combine("artifacts", "benchmarks");
        Directory.CreateDirectory(outputDirectory);
        string reportPath = Path.Combine(outputDirectory, "server-" + runId + ".json");
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, BenchmarkJsonContext.Default.ServerBenchmarkReport), ct);
        Console.WriteLine($"PASS report={Path.GetFullPath(reportPath)}");
    }

    private static async Task<IReadOnlyList<ServerBenchmarkResult>> RunScenariosAsync(
        string server, string runId, string cacheDirectory, int payloadBytes, int seconds,
        int[] concurrencyLevels, CancellationToken ct)
    {
        await using NacosClient cached = NacosClient.Create(CreateOptions(server, cacheDirectory, snapshots: true));
        await using NacosClient uncached = NacosClient.Create(CreateOptions(server, cacheDirectory, snapshots: false));
        await Task.WhenAll(cached.ConnectAsync(ct), uncached.ConnectAsync(ct));

        var readKey = new NacosConfigKey("read-" + runId + ".txt", Group);
        var readService = new NacosServiceKey("read-" + runId, Group);
        NacosConfigKey[] writeKeys = Enumerable.Range(0, concurrencyLevels.Max())
            .Select(i => new NacosConfigKey($"write-{runId}-{i}.txt", Group)).ToArray();
        NacosServiceKey[] writeServices = Enumerable.Range(0, writeKeys.Length)
            .Select(i => new NacosServiceKey($"write-{runId}-{i}", Group)).ToArray();
        NacosInstance[] readInstances = Enumerable.Range(0, NamingInstances)
            .Select(i => new NacosInstance("127.0.0.1", 21000 + i)).ToArray();
        NacosInstance[] writeInstances = Enumerable.Range(0, writeKeys.Length)
            .Select(i => new NacosInstance("127.0.0.1", 22000 + i)).ToArray();
        string content = new('r', payloadBytes);
        string[] publishedContent = [new('a', payloadBytes), new('b', payloadBytes)];
        int[] publishCounters = new int[writeKeys.Length];
        var results = new List<ServerBenchmarkResult>();
        Console.WriteLine($"run={runId} server={server} payloadBytes={payloadBytes} namingInstances={NamingInstances}");

        try
        {
            await uncached.Config.PublishConfigAsync(readKey, content, "text", ct: ct);
            NacosConfigResult initial = await WaitForConfigAsync(cached.Config, readKey, content, ct);
            await uncached.Naming.RegisterInstancesAsync(readService, readInstances, ct);
            using (var ready = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                ready.CancelAfter(TimeSpan.FromSeconds(30));
                while ((await uncached.Naming.GetInstancesAsync(readService, ct: ready.Token)).Instances.Count != NamingInstances)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, ready.Token);
                }
            }

            foreach (int concurrency in concurrencyLevels)
            {
                await RunAsync("ConfigReadNoSnapshot", async (_, token) =>
                    RequireRemote(await uncached.Config.GetConfigAsync(readKey, token), content));
                await RunAsync("ConfigReadWithSnapshot", async (_, token) =>
                    RequireRemote(await cached.Config.GetConfigAsync(readKey, token), content));
                await RunAsync("ConfigConditionalRead", async (_, token) =>
                    RequireRemote(await cached.Config.GetConfigConditionalAsync(readKey, initial.Md5!, token), content));
                await RunAsync("ConfigPublish", (worker, token) => uncached.Config.PublishConfigAsync(
                    writeKeys[worker], publishedContent[publishCounters[worker]++ & 1], "text", ct: token));
                await RunAsync("NamingQuery32", async (_, token) =>
                {
                    NacosServiceInfo info = await uncached.Naming.GetInstancesAsync(readService, ct: token);
                    if (info.FromLocalCache || info.Instances.Count != NamingInstances)
                    {
                        throw new InvalidOperationException("The naming query did not return all remote instances.");
                    }
                });
                await RunAsync("RegistrationCycle", async (worker, token) =>
                {
                    await uncached.Naming.RegisterInstanceAsync(writeServices[worker], writeInstances[worker], token);
                    await uncached.Naming.DeregisterInstanceAsync(writeServices[worker], writeInstances[worker], token);
                });

                async Task RunAsync(string name, Func<int, CancellationToken, Task> operation)
                {
                    await MeasureAsync(name, concurrency, WarmupSeconds, operation, ct);
                    ServerBenchmarkResult result = await MeasureAsync(name, concurrency, seconds, operation, ct);
                    results.Add(result);
                    Console.WriteLine(FormattableString.Invariant(
                        $"{name} concurrency={concurrency} operations={result.Operations} ops/s={result.OperationsPerSecond:F2} p50={result.P50Milliseconds:F3}ms p95={result.P95Milliseconds:F3}ms p99={result.P99Milliseconds:F3}ms"));
                }
            }
        }
        finally
        {
            // Each key and service is unique to this run. Finish cleanup even after Ctrl+C.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Task[] removeConfigs = writeKeys.Append(readKey)
                .Select(key => uncached.Config.RemoveConfigAsync(key, cleanup.Token)).ToArray();
            Task[] deregister = writeInstances.Select((instance, worker) =>
                uncached.Naming.DeregisterInstanceAsync(writeServices[worker], instance, cleanup.Token)).ToArray();
            await Task.WhenAll(removeConfigs.Concat(deregister).Append(
                uncached.Naming.DeregisterInstancesAsync(readService, readInstances, cleanup.Token)));
        }

        return results;
    }

    private static NacosOptions CreateOptions(string server, string cacheDirectory, bool snapshots) => new()
    {
        ServerAddresses = [server],
        Namespace = Environment.GetEnvironmentVariable("NACOS_BENCHMARK_NAMESPACE") ?? "public",
        UserName = Environment.GetEnvironmentVariable("NACOS_BENCHMARK_USERNAME"),
        Password = Environment.GetEnvironmentVariable("NACOS_BENCHMARK_PASSWORD"),
        LocalCacheDirectory = cacheDirectory,
        Config = { EnableLocalCache = snapshots },
        Naming = { EnableLocalCache = false },
    };

    private static async Task<NacosConfigResult> WaitForConfigAsync(
        INacosConfigClient config, NacosConfigKey key, string content, CancellationToken ct)
    {
        using var ready = CancellationTokenSource.CreateLinkedTokenSource(ct);
        ready.CancelAfter(TimeSpan.FromSeconds(30));
        while (true)
        {
            NacosConfigResult result = await config.GetConfigAsync(key, ready.Token);
            if (!result.FromLocalCache && result.Content == content)
            {
                return result;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, ready.Token);
        }
    }

    private static void RequireRemote(NacosConfigResult result, string content)
    {
        if (result.FromLocalCache || result.Content != content)
        {
            throw new InvalidOperationException("The configuration read did not return the expected remote value.");
        }
    }

    private static async Task<ServerBenchmarkResult> MeasureAsync(
        string name, int concurrency, int seconds, Func<int, CancellationToken, Task> operation, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        TimeSpan duration = TimeSpan.FromSeconds(seconds);
        Task<List<double>>[] workers = Enumerable.Range(0, concurrency).Select(WorkAsync).ToArray();
        List<double>[] samples = await Task.WhenAll(workers);
        clock.Stop();
        double[] latencies = samples.SelectMany(values => values).Order().ToArray();
        return new ServerBenchmarkResult(name, concurrency, latencies.Length, clock.Elapsed.TotalSeconds,
            latencies.Length / clock.Elapsed.TotalSeconds, latencies.Average(),
            Percentile(0.50), Percentile(0.95), Percentile(0.99), latencies[^1]);

        double Percentile(double fraction) => latencies[(int)Math.Ceiling(latencies.Length * fraction) - 1];

        async Task<List<double>> WorkAsync(int worker)
        {
            var latencies = new List<double>();
            while (clock.Elapsed < duration)
            {
                ct.ThrowIfCancellationRequested();
                long started = Stopwatch.GetTimestamp();
                await operation(worker, ct);
                latencies.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }

            return latencies;
        }
    }

    private static int PositiveInteger(string variable, string fallback) =>
        PositiveIntegerValue(Environment.GetEnvironmentVariable(variable) ?? fallback);

    private static int PositiveIntegerValue(string value) =>
        int.TryParse(value, out int parsed) && parsed > 0
            ? parsed
            : throw new ArgumentException("Benchmark duration, payload size and concurrency must be positive integers.");
}
