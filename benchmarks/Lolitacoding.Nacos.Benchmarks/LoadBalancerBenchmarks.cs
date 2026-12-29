using BenchmarkDotNet.Attributes;
using Lolitacoding.Nacos.Naming;

namespace Lolitacoding.Nacos.Benchmarks;

[MemoryDiagnoser]
public class LoadBalancerBenchmarks
{
    private readonly NacosRoundRobinLoadBalancer _roundRobin = new();
    private readonly NacosWeightedRandomLoadBalancer _weightedRandom = new();
    private readonly NacosClusterAwareLoadBalancer _clusterAware = new("local");
    private NacosInstance[] _instances = [];

    [Params(1, 32, 256)]
    public int InstanceCount { get; set; }

    [GlobalSetup]
    public void Setup() => _instances = Enumerable.Range(1, InstanceCount)
        .Select(i => new NacosInstance("127.0.0.1", 10000 + i, weight: i,
            clusterName: i % 2 == 0 ? "remote" : "local"))
        .ToArray();

    [Benchmark]
    public NacosInstance? RoundRobin() => _roundRobin.Select(_instances);

    [Benchmark]
    public NacosInstance? WeightedRandom() => _weightedRandom.Select(_instances);

    [Benchmark]
    public NacosInstance? ClusterAware() => _clusterAware.Select(_instances);
}
