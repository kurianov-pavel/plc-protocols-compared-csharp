using Google.Protobuf;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using Org.Eclipse.Tahu.Protobuf;
using Metric = Org.Eclipse.Tahu.Protobuf.Payload.Types.Metric;

namespace Bench;

/// <summary>The Sparkplug B names this test uses: group Plant1, edge node Line3Edge, device Line3.</summary>
public static class Sparkplug
{
    public const string Group = "Plant1";
    public const string Node = "Line3Edge";
    public const string Device = "Line3";

    public static string Topic(string type, bool device) =>
        device ? $"spBv1.0/{Group}/{type}/{Node}/{Device}" : $"spBv1.0/{Group}/{type}/{Node}";

    public static ulong Now() => (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static Metric Metric(LineTag tag, uint step, bool birth)
    {
        var metric = new Metric { Alias = tag.Alias, Timestamp = Now() };
        if (birth)
        {
            metric.Name = tag.Name;
            metric.Datatype = (uint)tag.SparkplugType;
        }
        object value = Line3.ValueAt(tag, step);
        switch (tag.Kind)
        {
            case Kind.Bool: metric.BooleanValue = (bool)value; break;
            case Kind.Float: metric.FloatValue = (float)value; break;
            case Kind.Count: metric.IntValue = (uint)value; break;
            default: metric.StringValue = (string)value; break;
        }
        return metric;
    }
}

/// <summary>
/// The device's side of MQTT: the device is a Sparkplug B edge node and publishes its own values.
/// It sends NBIRTH and DBIRTH once, then a DDATA with the changed tags at every step, QoS 0 as Sparkplug asks.
/// </summary>
public sealed class MqttDevice(string host, int port) : IDevice
{
    private readonly IMqttClient _mqtt = new MqttClientFactory().CreateMqttClient();
    private ulong _seq;

    public string Protocol => "MQTT";

    public async Task ConnectAsync(CancellationToken ct)
    {
        await _mqtt.ConnectAsync(new MqttClientOptionsBuilder()
            .WithTcpServer(host, port)
            .WithClientId(Sparkplug.Node)
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithCleanSession(true)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(10))
            .Build(), ct);

        var nodeBirth = new Payload { Timestamp = Sparkplug.Now(), Seq = _seq = 0 };
        nodeBirth.Metrics.Add(new Metric { Name = "bdSeq", Datatype = (uint)DataType.Uint64, LongValue = 0 });
        await PublishAsync(Sparkplug.Topic("NBIRTH", device: false), nodeBirth, ct);
    }

    /// <summary>Step 0 goes out as DBIRTH with names and types; every later step as DDATA with aliases only.</summary>
    public async Task WriteAsync(uint step, IReadOnlyList<LineTag> tags, CancellationToken ct)
    {
        bool birth = step == 0;
        var payload = new Payload { Timestamp = Sparkplug.Now(), Seq = _seq = (_seq + 1) % 256 };
        foreach (LineTag tag in birth ? Line3.Tags : tags)
            payload.Metrics.Add(Sparkplug.Metric(tag, step, birth));
        await PublishAsync(Sparkplug.Topic(birth ? "DBIRTH" : "DDATA", device: true), payload, ct);
    }

    private Task PublishAsync(string topic, Payload payload, CancellationToken ct) =>
        _mqtt.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload.ToByteArray())
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce)
            .Build(), ct);

    public async ValueTask DisposeAsync()
    {
        if (_mqtt.IsConnected) await _mqtt.DisconnectAsync();
        _mqtt.Dispose();
    }
}

/// <summary>
/// The client's side of MQTT: a Sparkplug host that subscribes to the device's messages.
/// The broker pushes every DDATA as it arrives. After a lost connection the reader connects again every second.
/// </summary>
public sealed class MqttReader(string host, int port) : IReader
{
    public string Protocol => "MQTT";
    public string Note => "QoS 0, clean session, keep-alive 10 s";

    public async Task RunAsync(Recorder recorder, CancellationToken stopping)
    {
        using IMqttClient mqtt = new MqttClientFactory().CreateMqttClient();
        mqtt.ApplicationMessageReceivedAsync += e =>
        {
            recorder.Message();
            Payload payload = Payload.Parser.ParseFrom(e.ApplicationMessage.Payload);
            foreach (Metric metric in payload.Metrics)
                if (metric.Alias == Line3.Sequence.Alias && metric.ValueCase == Metric.ValueOneofCase.IntValue)
                    recorder.Seen(metric.IntValue);
            return Task.CompletedTask;
        };

        bool first = true;
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                if (!mqtt.IsConnected)
                {
                    await mqtt.ConnectAsync(new MqttClientOptionsBuilder()
                        .WithTcpServer(host, port)
                        .WithClientId("BenchReader")
                        .WithProtocolVersion(MqttProtocolVersion.V311)
                        .WithCleanSession(true)
                        .WithKeepAlivePeriod(TimeSpan.FromSeconds(10))
                        .WithTimeout(TimeSpan.FromSeconds(5))
                        .Build(), stopping);
                    await mqtt.SubscribeAsync(new MqttClientSubscribeOptionsBuilder()
                        .WithTopicFilter(Sparkplug.Topic("DBIRTH", device: true))
                        .WithTopicFilter(Sparkplug.Topic("DDATA", device: true))
                        .Build(), stopping);
                    if (!first) recorder.Reconnected();
                    first = false;
                }
            }
            catch (Exception e) when (!stopping.IsCancellationRequested)
            {
                Log.Write($"MQTT reader: {e.Message}");
            }

            await Task.Delay(1000, stopping).ContinueWith(_ => { });
        }
    }
}
