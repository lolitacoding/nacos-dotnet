using BenchmarkDotNet.Running;
using Lolitacoding.Nacos.Benchmarks;

if (args is ["--server"])
{
    using var cancellation = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        cancellation.Cancel();
    };

    await ServerBenchmarks.RunAsync(cancellation.Token);
}
else
{
    // BenchmarkDotNet 0.15.8's external-process SDK validator does not recognize .NET 11.
    BenchmarkSwitcher.FromAssembly(typeof(LoadBalancerBenchmarks).Assembly).Run([.. args, "--inProcess"]);
}
