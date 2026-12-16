using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;

namespace Bench;

/// <summary>Opens an OPC UA session. Anonymous, SecurityPolicy None, every server certificate accepted: a local test only.</summary>
public static class OpcUa
{
    public static async Task<ISession> ConnectAsync(string endpointUrl, string applicationName, CancellationToken ct)
    {
        ITelemetryContext telemetry = DefaultTelemetry.Create(builder => builder.SetMinimumLevel(LogLevel.None));
        var application = new ApplicationInstance(telemetry)
        {
            ApplicationName = applicationName,
            ApplicationType = ApplicationType.Client
        };

        string pkiRoot = Path.Combine(AppContext.BaseDirectory, "pki");
        ApplicationConfiguration config = await application
            .Build($"urn:localhost:{applicationName}", $"uri:{applicationName}")
            .AsClient()
            .AddSecurityConfiguration(
                ApplicationConfigurationBuilder.CreateDefaultApplicationCertificates(
                    $"CN={applicationName}", CertificateStoreType.Directory, Path.Combine(pkiRoot, "own")),
                pkiRoot)
            .SetAutoAcceptUntrustedCertificates(true)
            .CreateAsync(ct);
        await application.CheckApplicationInstanceCertificatesAsync(silent: true, lifeTimeInMonths: null, ct);

        EndpointDescription description =
            await CoreClientUtils.SelectEndpointAsync(config, endpointUrl, useSecurity: false, telemetry, ct)
            ?? throw new InvalidOperationException($"No OPC UA endpoint found at {endpointUrl}");
        // The server names its endpoint by its own host name and port. The reader has to keep going
        // through the counting proxy, so it connects to the address it was given, not to the one the server names.
        description.EndpointUrl = endpointUrl;
        var endpoint = new ConfiguredEndpoint(null, description, EndpointConfiguration.Create(config));

        return await new DefaultSessionFactory(telemetry).CreateAsync(
            config, endpoint, updateBeforeConnect: false, sessionName: applicationName,
            sessionTimeout: 60_000, identity: new UserIdentity(), preferredLocales: default, ct);
    }

    public static Variant ToVariant(LineTag tag, object value) => tag.Kind switch
    {
        Kind.Bool => new Variant((bool)value),
        Kind.Float => new Variant((float)value),
        Kind.Count => new Variant((uint)value),
        _ => new Variant((string)value)
    };
}

/// <summary>The driver's side of OPC UA: writes the new values into the simulator with the Write service.</summary>
public sealed class OpcUaDevice(string endpoint) : IDevice
{
    private ISession? _session;

    public string Protocol => "OPC UA";

    public async Task ConnectAsync(CancellationToken ct) => _session = await OpcUa.ConnectAsync(endpoint, "BenchDriver", ct);

    public async Task WriteAsync(uint step, IReadOnlyList<LineTag> tags, CancellationToken ct)
    {
        WriteValue[] values = [.. tags.Select(tag => new WriteValue
        {
            NodeId = NodeId.Parse(tag.NodeId),
            AttributeId = Attributes.Value,
            Value = new DataValue(OpcUa.ToVariant(tag, Line3.ValueAt(tag, step)))
        })];

        WriteResponse response = await _session!.WriteAsync(null, values, ct);
        for (int n = 0; n < values.Length; n++)
            if (StatusCode.IsBad(response.Results[n]))
                throw new InvalidOperationException($"OPC UA write to {values[n].NodeId} refused: {response.Results[n]}");
    }

    public ValueTask DisposeAsync()
    {
        _session?.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// The client's side of OPC UA: a subscription. The server samples the tags and sends what changed,
/// once per publishing interval. When the keep-alive fails, the reader opens a new session and subscribes again.
/// </summary>
public sealed class OpcUaReader(string endpoint, int publishingMs, int samplingMs) : IReader
{
    public string Protocol => "OPC UA";
    public string Note { get; private set; } = "";

    public async Task RunAsync(Recorder recorder, CancellationToken stopping)
    {
        bool first = true;
        while (!stopping.IsCancellationRequested)
        {
            ISession? session = null;
            using var lost = new CancellationTokenSource();
            try
            {
                session = await OpcUa.ConnectAsync(endpoint, "BenchReader", stopping);
                if (!first) recorder.Reconnected();
                first = false;

                session.KeepAliveInterval = 1000;
                session.KeepAlive += (_, e) =>
                {
                    if (!ServiceResult.IsBad(e.Status) || lost.IsCancellationRequested) return;
                    Log.Write($"OPC UA reader: keep-alive failed ({e.Status?.StatusCode})");
                    lost.Cancel();
                };

#pragma warning disable CS0618 // the classic Subscription API is marked obsolete in version 2.0 of the stack
                var subscription = new Subscription(session.DefaultSubscription)
                {
                    PublishingInterval = publishingMs,
                    PublishingEnabled = true
                };
                uint sequenceHandle = 0;
                foreach (LineTag tag in Line3.Tags)
                {
                    var item = new MonitoredItem(subscription.DefaultItem)
                    {
                        StartNodeId = NodeId.Parse(tag.NodeId),
                        AttributeId = Attributes.Value,
                        SamplingInterval = samplingMs,
                        QueueSize = 10,
                        DiscardOldest = true
                    };
                    subscription.AddItem(item);
                    if (tag == Line3.Sequence) sequenceHandle = item.ClientHandle;
                }

                subscription.FastDataChangeCallback = (_, notification, _) =>
                {
                    recorder.Message();
                    foreach (MonitoredItemNotification change in notification.MonitoredItems)
                        if (change.ClientHandle == sequenceHandle && change.Value.Value is uint step)
                            recorder.Seen(step);
                };
#pragma warning restore CS0618

                session.AddSubscription(subscription);
                await subscription.CreateAsync(stopping);
                MonitoredItem probe = subscription.MonitoredItems.First();
                Note = $"asked for publishing {publishingMs} ms and sampling {samplingMs} ms, " +
                       $"the server gives {subscription.CurrentPublishingInterval} ms and {probe.Status.SamplingInterval} ms";

                using var linked = CancellationTokenSource.CreateLinkedTokenSource(stopping, lost.Token);
                await Task.Delay(Timeout.Infinite, linked.Token);
            }
            catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
            {
            }
            catch (Exception e) when (!stopping.IsCancellationRequested)
            {
                Log.Write($"OPC UA reader: {e.Message}");
            }

            session?.Dispose();
            if (!stopping.IsCancellationRequested) await Task.Delay(1000, stopping).ContinueWith(_ => { });
        }
    }
}
