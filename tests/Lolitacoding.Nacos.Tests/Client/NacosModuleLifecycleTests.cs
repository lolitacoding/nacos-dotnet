using System.Reflection;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Internal;
using Lolitacoding.Nacos.Protocol;
using Lolitacoding.Nacos.Protocol.Messages;
using Lolitacoding.Nacos.Tests.Transport;
using Lolitacoding.Nacos.Transport;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Lolitacoding.Nacos.Tests.Client;

public sealed class NacosModuleLifecycleTests
{
    private static readonly NacosServerAddress Server = NacosServerAddress.Parse("127.0.0.1:8848");
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    [Theory]
    [InlineData(NacosModules.Config, "config")]
    [InlineData(NacosModules.Naming, "naming")]
    [InlineData(NacosModules.Lock, "lock")]
    [InlineData(NacosModules.AI, "ai")]
    public async Task ConcurrentCallers_ShareOneHandshakeAcrossIndependentCancellations(
        NacosModules module, string expectedLabel)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var stream = new FakeNacosDuplexStream { AutoAckSetup = false };
        var channels = new FakeNacosChannelFactory(address =>
            new FakeNacosChannel(address, FakeServerCheck.Responding(), stream));
        await using NacosClient client = CreateClient(channels);
        using var initiator = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var waiter = CancellationTokenSource.CreateLinkedTokenSource(ct);

        Task first = client.ConnectModulesAsync(module, initiator.Token);
        Task second = client.ConnectModulesAsync(module, waiter.Token);
        Task survivor = client.ConnectModulesAsync(module, ct);
        await initiator.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => first.WaitAsync(TestTimeout, ct));
        second.IsCompleted.ShouldBeFalse();
        await waiter.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => second.WaitAsync(TestTimeout, ct));
        survivor.IsCompleted.ShouldBeFalse();

        stream.Push(TestPayload.ForRequest(new SetupAckRequest { AbilityTable = [] }));
        await survivor.WaitAsync(TestTimeout, ct);
        await client.ConnectModulesAsync(module, ct).WaitAsync(TestTimeout, ct);
        channels.RequestedAddresses.ShouldHaveSingleItem();
        var setup = PayloadCodec.Decode<ConnectionSetupRequest>(stream.Written.ShouldHaveSingleItem())!;
        setup.Labels![ProtocolHeaders.Module].ShouldBe(expectedLabel);
    }

    [Theory]
    [InlineData(NacosModules.Config)]
    [InlineData(NacosModules.Naming)]
    [InlineData(NacosModules.Lock)]
    [InlineData(NacosModules.AI)]
    public async Task SharedHandshakeTimeout_ReleasesTheFailedChannelAndAllowsANewAttempt(NacosModules module)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider();
        var stalled = new FakeNacosChannel(Server, FakeServerCheck.Responding(),
            new FakeNacosDuplexStream { AutoAckSetup = false });
        var replacement = new FakeNacosChannel(Server, FakeServerCheck.Responding(), new FakeNacosDuplexStream());
        var candidates = new Queue<FakeNacosChannel>([stalled, replacement]);
        var channels = new FakeNacosChannelFactory(_ => candidates.Dequeue());
        var options = new NacosOptions
        {
            ServerAddresses = [Server.Original],
            ConnectionTimeout = TimeSpan.FromSeconds(2),
        };
        await using NacosClient client = CreateClient(channels, options, clock);

        Task first = client.ConnectModulesAsync(module, ct);
        Task second = client.ConnectModulesAsync(module, ct);
        clock.Advance(options.ConnectionTimeout);
        await Should.ThrowAsync<NacosConnectionException>(() => first.WaitAsync(TestTimeout, ct));
        await Should.ThrowAsync<NacosConnectionException>(() => second.WaitAsync(TestTimeout, ct));
        channels.RequestedAddresses.ShouldHaveSingleItem();
        stalled.Stream.Disposed.ShouldBeTrue();
        stalled.Disposed.ShouldBeTrue();

        await client.ConnectModulesAsync(module, ct).WaitAsync(TestTimeout, ct);
        channels.RequestedAddresses.Count.ShouldBe(2);
        replacement.Disposed.ShouldBeFalse();
        await client.DisposeAsync();
        replacement.Stream.Disposed.ShouldBeTrue();
        replacement.Disposed.ShouldBeTrue();
    }

    [Fact]
    public async Task ExplicitPreconnection_RestartsAnExhaustedOptionalModuleAndReplaysOnce()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var options = new NacosOptions { Optional = true };
        options.Reconnect.InitialDelay = TimeSpan.Zero;
        options.Reconnect.MaxAttempts = 1;
        var stream = new FakeNacosDuplexStream { AutoAckSetup = false };
        int attempts = 0;
        int replays = 0;
        var channels = new FakeNacosChannelFactory(address => ++attempts <= 2
            ? new FakeNacosChannel(address, _ => throw new NacosConnectionException("offline"), new FakeNacosDuplexStream())
            : new FakeNacosChannel(address, FakeServerCheck.Responding(), stream));
        await using var module = new NacosLazyModuleConnection(
            options, NacosConnectionModule.Config, [Server], channels, new FakeTimeProvider(), NullLogger.Instance);
        module.Reconnected += (_, _) =>
        {
            Interlocked.Increment(ref replays);
            return Task.CompletedTask;
        };

        await module.ConnectAsync(ct);
        module.State.ShouldBe(NacosTransportState.Disconnected);
        attempts.ShouldBe(2);
        using var initiator = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task first = module.ConnectAsync(initiator.Token);
        Task second = module.ConnectAsync(ct);
        await initiator.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => first.WaitAsync(TestTimeout, ct));
        second.IsCompleted.ShouldBeFalse();
        stream.Push(TestPayload.ForRequest(new SetupAckRequest { AbilityTable = [] }));
        await second.WaitAsync(TestTimeout, ct);

        module.State.ShouldBe(NacosTransportState.Connected);
        attempts.ShouldBe(3);
        replays.ShouldBe(1);
        SubscriberCount(module.ServerList).ShouldBe(1);
    }

    [Fact]
    public async Task ClientDisposal_CancelsEveryPendingModuleAndPreventsReactivation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var pending = new List<FakeNacosChannel>();
        var channels = new FakeNacosChannelFactory(address =>
        {
            var channel = new FakeNacosChannel(address, FakeServerCheck.Responding(),
                new FakeNacosDuplexStream { AutoAckSetup = false });
            pending.Add(channel);
            return channel;
        });
        await using NacosClient client = CreateClient(channels);
        const NacosModules all = NacosModules.Config | NacosModules.Naming | NacosModules.Lock | NacosModules.AI;
        Task opening = client.ConnectModulesAsync(all, ct);
        pending.Count.ShouldBe(4);

        Task first = client.DisposeAsync().AsTask();
        Task second = client.DisposeAsync().AsTask();
        await Task.WhenAll(first, second).WaitAsync(TestTimeout, ct);

        await Should.ThrowAsync<OperationCanceledException>(() => opening.WaitAsync(TestTimeout, ct));
        pending.ShouldAllBe(channel => channel.Disposed && channel.Stream.Disposed);
        client.GetServerStatus(NacosModules.Config).ShouldBe(NacosServerStatus.Down);
        client.GetServerStatus(NacosModules.Naming).ShouldBe(NacosServerStatus.Down);
        client.GetServerStatus(NacosModules.Lock).ShouldBe(NacosServerStatus.Down);
        await Should.ThrowAsync<ObjectDisposedException>(() => client.ConnectModulesAsync(all, ct));
        channels.RequestedAddresses.Count.ShouldBe(4);
    }

    [Fact]
    public async Task OverlappingSelections_ReuseActiveModulesAndSkipHttpOnlyAI()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var options = new NacosOptions { ServerAddresses = [Server.Original] };
        options.AI.TransportMode = NacosAITransportMode.Http;
        var channels = new FakeNacosChannelFactory(address =>
            new FakeNacosChannel(address, FakeServerCheck.Responding(), new FakeNacosDuplexStream()));
        await using NacosClient client = CreateClient(channels, options);

        await client.ConnectModulesAsync(NacosModules.None, ct);
        await client.ConnectModulesAsync(NacosModules.AI, ct);
        channels.RequestedAddresses.ShouldBeEmpty();

        await client.ConnectModulesAsync(NacosModules.Lock | NacosModules.Config | NacosModules.AI, ct);
        client.GetServerStatus(NacosModules.Lock).ShouldBe(NacosServerStatus.Up);
        client.GetServerStatus(NacosModules.Config).ShouldBe(NacosServerStatus.Up);
        client.GetServerStatus(NacosModules.Naming).ShouldBe(NacosServerStatus.Down);
        channels.RequestedAddresses.Count.ShouldBe(2);

        await client.ConnectModulesAsync(NacosModules.Naming | NacosModules.Lock, ct);
        await client.ConnectAsync(ct);
        client.GetServerStatus(NacosModules.Naming).ShouldBe(NacosServerStatus.Up);
        channels.RequestedAddresses.Count.ShouldBe(3);
    }

    [Fact]
    public async Task InvalidSelections_AreRejectedBeforeAnyModuleIsActivated()
    {
        var channels = new FakeNacosChannelFactory(_ => throw new InvalidOperationException());
        await using NacosClient client = CreateClient(channels);

        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => client.ConnectModulesAsync(
            NacosModules.Config | (NacosModules)16, TestContext.Current.CancellationToken));
        Should.Throw<ArgumentOutOfRangeException>(() => client.GetServerStatus(NacosModules.None));
        Should.Throw<ArgumentOutOfRangeException>(() => client.GetServerStatus(NacosModules.AI));
        Should.Throw<ArgumentOutOfRangeException>(() => client.GetServerStatus(NacosModules.Config | NacosModules.Naming));
        channels.RequestedAddresses.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentDisposal_WaitsForTheReaderOfAnOpeningOrEstablishedConnection(bool established)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var stream = new FakeNacosDuplexStream { AutoAckSetup = established };
        var channel = new FakeNacosChannel(Server, FakeServerCheck.Responding(), stream);
        var channels = new FakeNacosChannelFactory(_ => channel);
        await using var module = new NacosLazyModuleConnection(
            new NacosOptions(), NacosConnectionModule.Config, [Server], channels, new FakeTimeProvider(), NullLogger.Instance);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        module.ServerRequestReceived += async (_, streamToken) =>
        {
            started.TrySetResult();
            using var registration = streamToken.Register(() => canceled.TrySetResult());
            await release.Task.WaitAsync(TestTimeout, ct);
            return null;
        };

        Task opening = module.ConnectAsync(ct);
        if (established)
        {
            await opening.WaitAsync(TestTimeout, ct);
        }

        // Hold a real read-loop callback across cancellation, including before setup completes.
        stream.Push(TestPayload.ForRequest(new ConfigChangeNotifyRequest()));
        await started.Task.WaitAsync(TestTimeout, ct);
        SubscriberCount(module.ServerList).ShouldBe(1);
        Task first = module.DisposeAsync().AsTask();
        Task second = module.DisposeAsync().AsTask();
        try
        {
            await canceled.Task.WaitAsync(TestTimeout, ct);
            first.IsCompleted.ShouldBeFalse();
            second.IsCompleted.ShouldBeFalse();
            await Should.ThrowAsync<ObjectDisposedException>(() => module.ConnectAsync(ct));
        }
        finally
        {
            release.TrySetResult();
        }

        await Task.WhenAll(first, second).WaitAsync(TestTimeout, ct);
        if (!established)
        {
            await Should.ThrowAsync<OperationCanceledException>(() => opening.WaitAsync(TestTimeout, ct));
        }

        await module.DisposeAsync();
        SubscriberCount(module.ServerList).ShouldBe(0);
        module.State.ShouldBe(NacosTransportState.Disconnected);
        stream.Disposed.ShouldBeTrue();
        channel.Disposed.ShouldBeTrue();
        channels.RequestedAddresses.ShouldHaveSingleItem();
    }

    private static NacosClient CreateClient(
        FakeNacosChannelFactory channels, NacosOptions? options = null, FakeTimeProvider? clock = null) =>
        new(NacosClientFactory.Create(options ?? new NacosOptions { ServerAddresses = [Server.Original] },
            null, channels, clock ?? new FakeTimeProvider(), NullLoggerFactory.Instance));

    private static int SubscriberCount(NacosServerList servers)
    {
        // A disposed handler ignores subsequent address changes. Check that the shared list
        // actually releases it, including candidates that never reached the connected state.
        FieldInfo field = typeof(NacosServerList).GetField(nameof(NacosServerList.Changed),
            BindingFlags.Instance | BindingFlags.NonPublic).ShouldNotBeNull();
        return ((Delegate?)field.GetValue(servers))?.GetInvocationList().Length ?? 0;
    }
}
