using libplctag;

namespace Bench;

/// <summary>Creates libplctag handles for the ten Line 3 tags of the ab_server simulator.</summary>
public static class Logix
{
    public static Dictionary<LineTag, Tag> Tags(string gateway, TimeSpan timeout) =>
        Line3.Tags.ToDictionary(tag => tag, tag => new Tag
        {
            Name = tag.LogixTag,
            Gateway = gateway, // "host:port"; libplctag uses 44818 when the port is left out
            Path = "1,0",      // backplane 1, slot 0
            PlcType = PlcType.ControlLogix,
            Protocol = Protocol.ab_eip,
            Timeout = timeout
        });

    public static void Set(Tag handle, LineTag tag, uint step)
    {
        object value = Line3.ValueAt(tag, step);
        switch (tag.Kind)
        {
            case Kind.Bool: handle.SetInt32(0, (bool)value ? 1 : 0); break;
            case Kind.State: handle.SetInt32(0, Line3.StateCode((string)value)); break;
            case Kind.Float: handle.SetFloat32(0, (float)value); break;
            default: handle.SetInt32(0, (int)(uint)value); break;
        }
    }
}

/// <summary>The driver's side of EtherNet/IP: writes each changed tag with libplctag. The writes run in parallel.</summary>
public sealed class EtherNetIpDevice(string gateway) : IDevice
{
    private readonly Dictionary<LineTag, Tag> _tags = Logix.Tags(gateway, TimeSpan.FromSeconds(5));

    public string Protocol => "EtherNet/IP";

    public Task ConnectAsync(CancellationToken ct) => Task.WhenAll(_tags.Values.Select(tag => tag.InitializeAsync(ct)));

    public Task WriteAsync(uint step, IReadOnlyList<LineTag> tags, CancellationToken ct)
    {
        foreach (LineTag tag in tags) Logix.Set(_tags[tag], tag, step);
        return Task.WhenAll(tags.Select(tag => _tags[tag].WriteAsync(ct)));
    }

    public ValueTask DisposeAsync()
    {
        foreach (Tag tag in _tags.Values) tag.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// The client's side of EtherNet/IP: reads all ten tags on a fixed timer, like an HMI or a SCADA driver does.
/// The ten reads start together, so libplctag can pack them into one request where the PLC allows it.
/// libplctag reconnects by itself; a read that fails just fails until the PLC answers again.
/// </summary>
public sealed class EtherNetIpReader(string gateway, int pollMs) : IReader
{
    public string Protocol => "EtherNet/IP";
    public string Note => $"ten tag reads every {pollMs} ms, timeout 2 s";

    public async Task RunAsync(Recorder recorder, CancellationToken stopping)
    {
        Dictionary<LineTag, Tag> tags = Logix.Tags(gateway, TimeSpan.FromSeconds(2));
        bool failing = false;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(pollMs));
        try
        {
            do
            {
                try
                {
                    await Task.WhenAll(tags.Values.Select(tag => tag.ReadAsync(stopping)));
                    recorder.Message();
                    recorder.Seen((uint)tags[Line3.Sequence].GetInt32(0));
                    if (failing) recorder.Reconnected();
                    failing = false;
                }
                catch (Exception e) when (!stopping.IsCancellationRequested)
                {
                    if (!failing) Log.Write($"EtherNet/IP reader: {e.Message}");
                    failing = true;
                }
            }
            while (await timer.WaitForNextTickAsync(stopping));
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        finally
        {
            foreach (Tag tag in tags.Values) tag.Dispose();
        }
    }
}
