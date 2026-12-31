namespace Lolitacoding.Nacos;

/// <summary>Identifies the independent Nacos transports selected for startup or readiness.</summary>
[Flags]
public enum NacosModules
{
    /// <summary>Skip preconnection. Health checks require at least one module.</summary>
    None = 0,

    /// <summary>Configuration, including configuration listeners.</summary>
    Config = 1,

    /// <summary>Service registration and discovery.</summary>
    Naming = 2,

    /// <summary>The distributed lock service.</summary>
    Lock = 4,

    /// <summary>The AI registry's gRPC transport, when enabled. HTTP resources have no local readiness state.</summary>
    AI = 8,
}
