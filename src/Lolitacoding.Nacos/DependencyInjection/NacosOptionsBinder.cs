using System.Globalization;
using System.Net.Security;
using System.Security.Authentication;
using Microsoft.Extensions.Configuration;

namespace Lolitacoding.Nacos;

/// <summary>
/// Maps configuration values without reflection. The host and bootstrap provider compile the
/// same mapping. Runtime auth and encryption providers are supplied by configuration delegates.
/// </summary>
internal static class NacosOptionsBinder
{
    internal static void Bind(IConfigurationSection section, NacosOptions options)
    {
        string[] addresses = [.. section.GetSection(nameof(options.ServerAddresses)).GetChildren()
            .Select(child => child.Value ?? string.Empty)];
        if (addresses.Length > 0)
        {
            options.ServerAddresses = [.. options.ServerAddresses, .. addresses];
        }

        // Assigning the default namespace explicitly changes the address-server query.
        if (section[nameof(options.Namespace)] is string tenant)
        {
            options.Namespace = tenant;
        }

        options.GrpcPortOffset = Read(section, nameof(options.GrpcPortOffset), options.GrpcPortOffset);
        options.UserName = section[nameof(options.UserName)] ?? options.UserName;
        options.Password = section[nameof(options.Password)] ?? options.Password;
        options.AccessToken = section[nameof(options.AccessToken)] ?? options.AccessToken;
        options.RequestTimeout = Read(section, nameof(options.RequestTimeout), options.RequestTimeout);
        options.ConnectionTimeout = Read(section, nameof(options.ConnectionTimeout), options.ConnectionTimeout);
        options.HealthCheckInterval = Read(section, nameof(options.HealthCheckInterval), options.HealthCheckInterval);
        options.HealthCheckTimeout = Read(section, nameof(options.HealthCheckTimeout), options.HealthCheckTimeout);
        options.LocalCacheDirectory = section[nameof(options.LocalCacheDirectory)] ?? options.LocalCacheDirectory;
        options.ContextPath = section[nameof(options.ContextPath)] ?? options.ContextPath;
        options.Endpoint = section[nameof(options.Endpoint)] ?? options.Endpoint;
        options.EndpointPort = Read(section, nameof(options.EndpointPort), options.EndpointPort);
        options.EndpointContextPath = section[nameof(options.EndpointContextPath)] ?? options.EndpointContextPath;
        options.EndpointServerListName = section[nameof(options.EndpointServerListName)] ?? options.EndpointServerListName;
        options.EndpointQueryParams = section[nameof(options.EndpointQueryParams)] ?? options.EndpointQueryParams;
        options.EndpointRefreshInterval = Read(section, nameof(options.EndpointRefreshInterval), options.EndpointRefreshInterval);
        options.AppName = section[nameof(options.AppName)] ?? options.AppName;
        options.LocalClientIp = section[nameof(options.LocalClientIp)] ?? options.LocalClientIp;
        options.Optional = Read(section, nameof(options.Optional), options.Optional);

        BindAuthentication(section, options);
        BindReconnect(section.GetSection(nameof(options.Reconnect)), options.Reconnect);
        BindConfig(section.GetSection(nameof(options.Config)), options.Config);
        BindNaming(section.GetSection(nameof(options.Naming)), options.Naming);
        BindAI(section.GetSection(nameof(options.AI)), options.AI);
        BindTls(section.GetSection(nameof(options.Tls)), options.Tls);
    }

    private static void BindAuthentication(IConfigurationSection section, NacosOptions options)
    {
        IConfigurationSection oidc = section.GetSection(nameof(options.Oidc));
        if (oidc.GetChildren().Any())
        {
            NacosOidcOptions target = options.Oidc ??= new NacosOidcOptions();
            target.IssuerUri = oidc[nameof(target.IssuerUri)] ?? target.IssuerUri;
            target.ClientId = oidc[nameof(target.ClientId)] ?? target.ClientId;
            target.ClientSecret = oidc[nameof(target.ClientSecret)] ?? target.ClientSecret;
            target.Scope = oidc[nameof(target.Scope)] ?? target.Scope;
            target.TokenEndpoint = oidc[nameof(target.TokenEndpoint)] ?? target.TokenEndpoint;
        }

        IConfigurationSection ram = section.GetSection(nameof(options.Ram));
        if (ram.GetChildren().Any())
        {
            NacosRamOptions target = options.Ram ??= new NacosRamOptions();
            target.AccessKey = ram[nameof(target.AccessKey)] ?? target.AccessKey;
            target.SecretKey = ram[nameof(target.SecretKey)] ?? target.SecretKey;
            target.SignatureRegionId = ram[nameof(target.SignatureRegionId)] ?? target.SignatureRegionId;
        }
    }

    private static void BindReconnect(IConfigurationSection section, NacosReconnectOptions options)
    {
        options.InitialDelay = Read(section, nameof(options.InitialDelay), options.InitialDelay);
        options.MaxDelay = Read(section, nameof(options.MaxDelay), options.MaxDelay);
        options.MaxAttempts = Read(section, nameof(options.MaxAttempts), options.MaxAttempts);
        options.Multiplier = ReadDouble(section, nameof(options.Multiplier), options.Multiplier);
        options.JitterFactor = ReadDouble(section, nameof(options.JitterFactor), options.JitterFactor);
    }

    private static void BindConfig(IConfigurationSection section, NacosConfigOptions options)
    {
        options.LongPollingTimeout = Read(section, nameof(options.LongPollingTimeout), options.LongPollingTimeout);
        options.VerifyMd5 = Read(section, nameof(options.VerifyMd5), options.VerifyMd5);
        options.EnableLocalCache = Read(section, nameof(options.EnableLocalCache), options.EnableLocalCache);
        options.DefaultContentType = section[nameof(options.DefaultContentType)] ?? options.DefaultContentType;
        options.FuzzyWatchResyncInterval = Read(section, nameof(options.FuzzyWatchResyncInterval), options.FuzzyWatchResyncInterval);
    }

    private static void BindNaming(IConfigurationSection section, NacosNamingOptions options)
    {
        options.HeartbeatInterval = Read(section, nameof(options.HeartbeatInterval), options.HeartbeatInterval);
        options.DefaultCluster = section[nameof(options.DefaultCluster)] ?? options.DefaultCluster;
        options.Ephemeral = Read(section, nameof(options.Ephemeral), options.Ephemeral);
        options.EnableLocalCache = Read(section, nameof(options.EnableLocalCache), options.EnableLocalCache);
        options.FuzzyWatchResyncInterval = Read(section, nameof(options.FuzzyWatchResyncInterval), options.FuzzyWatchResyncInterval);
        options.RedoDelay = Read(section, nameof(options.RedoDelay), options.RedoDelay);
        options.PushEmptyProtection = Read(section, nameof(options.PushEmptyProtection), options.PushEmptyProtection);
    }

    private static void BindAI(IConfigurationSection section, NacosAIOptions options)
    {
        options.EnableLocalCache = Read(section, nameof(options.EnableLocalCache), options.EnableLocalCache);
        options.CacheRefreshInterval = Read(section, nameof(options.CacheRefreshInterval), options.CacheRefreshInterval);
        options.AgentWatchTransport = ReadEnum(section, nameof(options.AgentWatchTransport), options.AgentWatchTransport);
        options.TransportMode = ReadEnum(section, nameof(options.TransportMode), options.TransportMode);
        options.PromptTransportMode = ReadOverride(section, nameof(options.PromptTransportMode), options.PromptTransportMode);
        options.McpTransportMode = ReadOverride(section, nameof(options.McpTransportMode), options.McpTransportMode);
        options.AgentTransportMode = ReadOverride(section, nameof(options.AgentTransportMode), options.AgentTransportMode);
    }

    private static void BindTls(IConfigurationSection section, NacosTlsOptions options)
    {
        options.AllowUntrustedCertificate = Read(section, nameof(options.AllowUntrustedCertificate), options.AllowUntrustedCertificate);
        options.ServerCertificateAuthority = section[nameof(options.ServerCertificateAuthority)] ?? options.ServerCertificateAuthority;
        options.ServerCertificateAuthorityFile = section[nameof(options.ServerCertificateAuthorityFile)] ?? options.ServerCertificateAuthorityFile;
        options.ClientCertificate = section[nameof(options.ClientCertificate)] ?? options.ClientCertificate;
        options.ClientCertificateFile = section[nameof(options.ClientCertificateFile)] ?? options.ClientCertificateFile;
        options.ClientCertificateKey = section[nameof(options.ClientCertificateKey)] ?? options.ClientCertificateKey;
        options.ClientCertificateKeyFile = section[nameof(options.ClientCertificateKeyFile)] ?? options.ClientCertificateKeyFile;
        options.ClientCertificateKeyPassword = section[nameof(options.ClientCertificateKeyPassword)] ?? options.ClientCertificateKeyPassword;
        IConfigurationSection protocols = section.GetSection(nameof(options.EnabledSslProtocols));
        if (protocols.Value is string value)
        {
            options.EnabledSslProtocols = ParseProtocols(protocols, value);
        }

        foreach (IConfigurationSection child in section.GetSection(nameof(options.CipherSuites)).GetChildren())
        {
            options.CipherSuites.Add(ParseEnum<TlsCipherSuite>(child));
        }
    }

    private static T Read<T>(IConfigurationSection section, string key, T current) where T : struct, IParsable<T>
    {
        if (section[key] is not string value)
        {
            return current;
        }

        return T.TryParse(value, CultureInfo.InvariantCulture, out T result)
            ? result
            : throw InvalidValue(section.GetSection(key));
    }

    private static double ReadDouble(IConfigurationSection section, string key, double current)
    {
        if (section[key] is not string value)
        {
            return current;
        }

        // Reject group separators so that a locale-specific 1,5 cannot become 15.
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double result)
            && double.IsFinite(result)
            ? result
            : throw InvalidValue(section.GetSection(key));
    }

    private static T ReadEnum<T>(IConfigurationSection section, string key, T current) where T : struct, Enum
    {
        IConfigurationSection child = section.GetSection(key);
        return child.Value is null ? current : ParseEnum<T>(child);
    }

    private static NacosAITransportMode? ReadOverride(
        IConfigurationSection section, string key, NacosAITransportMode? current)
    {
        IConfigurationSection child = section.GetSection(key);
        return child.Value switch
        {
            null => current,
            "" => null,
            _ => ParseEnum<NacosAITransportMode>(child),
        };
    }

    private static T ParseEnum<T>(IConfigurationSection section) where T : struct, Enum
    {
        if (section.Value is string value && !value.Contains(',')
            && Enum.TryParse(value, ignoreCase: true, out T result) && Enum.IsDefined(result))
        {
            return result;
        }

        throw InvalidValue(section);
    }

    private static SslProtocols ParseProtocols(IConfigurationSection section, string value)
    {
        if (!Enum.TryParse(value, ignoreCase: true, out SslProtocols protocols))
        {
            throw InvalidValue(section);
        }

        // SslProtocols permits flag combinations, including numeric values from configuration.
        SslProtocols remaining = protocols;
        foreach (SslProtocols flag in Enum.GetValues<SslProtocols>())
        {
            if ((protocols & flag) == flag)
            {
                remaining &= ~flag;
            }
        }

        return remaining == SslProtocols.None ? protocols : throw InvalidValue(section);
    }

    private static NacosConfigurationException InvalidValue(IConfigurationSection section) =>
        new($"Invalid Nacos configuration value at '{section.Path}'.");
}
