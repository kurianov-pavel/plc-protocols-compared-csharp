using System.Net;
using FluentModbus;

namespace Bench;

/// <summary>How the ten tags sit in 17 holding registers: a float or a count takes two, high word first.</summary>
public static class Registers
{
    public static short[] Encode(LineTag tag, uint step)
    {
        object value = Line3.ValueAt(tag, step);
        return tag.Kind switch
        {
            Kind.Bool => [(short)((bool)value ? 1 : 0)],
            Kind.State => [(short)Line3.StateCode((string)value)],
            Kind.Float => Split((uint)BitConverter.SingleToInt32Bits((float)value)),
            _ => Split((uint)value)
        };

        static short[] Split(uint bits) => [(short)(bits >> 16), (short)(bits & 0xFFFF)];
    }

    public static uint Count(ReadOnlySpan<short> registers, int at) =>
        (uint)(ushort)registers[at] << 16 | (ushort)registers[at + 1];
}

/// <summary>
/// The driver's side of Modbus TCP: writes the registers with function 16, Write Multiple Registers.
/// All ten tags go in one request; a single tag goes as its own registers.
/// </summary>
public sealed class ModbusDevice(IPEndPoint endpoint) : IDevice
{
    private readonly ModbusTcpClient _client = new();

    public string Protocol => "Modbus TCP";

    public Task ConnectAsync(CancellationToken ct)
    {
        _client.Connect(endpoint, ModbusEndianness.BigEndian);
        return Task.CompletedTask;
    }

    public async Task WriteAsync(uint step, IReadOnlyList<LineTag> tags, CancellationToken ct)
    {
        if (tags.Count == Line3.Tags.Count)
        {
            short[] all = [.. Line3.Tags.SelectMany(tag => Registers.Encode(tag, step))];
            await _client.WriteMultipleRegistersAsync(0, 0, all, ct);
            return;
        }
        foreach (LineTag tag in tags)
            await _client.WriteMultipleRegistersAsync(0, tag.Register, Registers.Encode(tag, step), ct);
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// The client's side of Modbus TCP: reads all 17 registers with function 3 on a fixed timer.
/// Modbus has no way to report a change, so the client asks again and again, whether anything changed or not.
/// </summary>
public sealed class ModbusReader(IPEndPoint endpoint, int pollMs) : IReader
{
    public string Protocol => "Modbus TCP";
    public string Note => $"one read of {Line3.RegisterCount} registers every {pollMs} ms";

    public async Task RunAsync(Recorder recorder, CancellationToken stopping)
    {
        var client = new ModbusTcpClient { ReadTimeout = 2000, WriteTimeout = 2000 };
        bool first = true;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(pollMs));
        try
        {
            do
            {
                try
                {
                    if (!client.IsConnected)
                    {
                        client.Connect(endpoint, ModbusEndianness.BigEndian);
                        if (!first) recorder.Reconnected();
                        first = false;
                    }
                    Memory<short> registers = await client.ReadHoldingRegistersAsync<short>(0, 0, Line3.RegisterCount, stopping);
                    recorder.Message();
                    recorder.Seen(Registers.Count(registers.Span, Line3.Sequence.Register));
                }
                catch (Exception e) when (!stopping.IsCancellationRequested)
                {
                    Log.Write($"Modbus reader: {e.Message}");
                    client.Dispose();
                    client = new ModbusTcpClient { ReadTimeout = 2000, WriteTimeout = 2000 };
                    await Task.Delay(1000, stopping);
                }
            }
            while (await timer.WaitForNextTickAsync(stopping));
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        finally
        {
            client.Dispose();
        }
    }
}
