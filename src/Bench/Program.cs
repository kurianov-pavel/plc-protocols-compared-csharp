using System.Diagnostics;
using System.Globalization;
using System.Net;
using Bench;
using libplctag;

// Usage (run from src/Bench, the four simulators must be up: docker compose up -d --build):
//   Bench latency [seconds] [period ms]   every step writes all ten tags            (default 60 s, a step every 500 ms)
//   Bench fast    [seconds] [period ms]   only the counter, faster than the reads  (default 30 s, every 20 ms)
//   Bench idle    [seconds]               only the counter, once a second          (default 60 s)
//   Bench cut     [seconds of cut]        all tags every 200 ms, the network freezes in the middle (default 10 s)
// Options: --poll <ms> for Modbus TCP and EtherNet/IP (default 100), --publishing <ms> and --sampling <ms> for OPC UA (default 100).

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var argList = args.ToList();
int poll = TakeOption("--poll", 100);
int publishing = TakeOption("--publishing", 100);
int sampling = TakeOption("--sampling", 100);
string command = argList.Count > 0 ? argList[0] : "latency";
int Arg(int index, int fallback) => argList.Count > index ? int.Parse(argList[index]) : fallback;

try
{
    var run = new Run(poll, publishing, sampling);
    switch (command)
    {
        case "latency": await run.LatencyAsync(Arg(1, 60), Arg(2, 500)); break;
        case "fast": await run.FastAsync(Arg(1, 30), Arg(2, 20)); break;
        case "idle": await run.IdleAsync(Arg(1, 60)); break;
        case "cut": await run.CutAsync(Arg(1, 10)); break;
        default: Console.WriteLine($"Unknown command '{command}'"); break;
    }
}
finally
{
    LibPlcTag.Shutdown(); // stops the native library's threads before the runtime goes away
}

int TakeOption(string name, int fallback)
{
    int at = argList.IndexOf(name);
    if (at < 0) return fallback;
    int value = int.Parse(argList[at + 1]);
    argList.RemoveRange(at, 2);
    return value;
}

namespace Bench
{
    public interface IDevice : IAsyncDisposable
    {
        string Protocol { get; }
        Task ConnectAsync(CancellationToken ct);
        Task WriteAsync(uint step, IReadOnlyList<LineTag> tags, CancellationToken ct);
    }

    public interface IReader
    {
        string Protocol { get; }
        string Note { get; }
        Task RunAsync(Recorder recorder, CancellationToken stopping);
    }

    /// <summary>
    /// One test run. The driver writes to each device directly; each reader reaches its device through a counting proxy.
    /// Every protocol gets its own driver loop, so a slow write on one protocol never delays the others.
    /// </summary>
    public sealed class Run(int pollMs, int publishingMs, int samplingMs)
    {
        // The device ports, and the proxy port in front of each one. 127.0.0.1, not localhost (see TcpTap).
        private const string Host = "127.0.0.1";

        private sealed record Lane(IDevice Device, IReader Reader, TcpTap Tap, Recorder Recorder);

        private static readonly IReadOnlyList<LineTag> All = Line3.Tags;
        private static readonly IReadOnlyList<LineTag> CounterOnly = [Line3.Sequence];

        public async Task LatencyAsync(int seconds, int periodMs)
        {
            Header($"latency: {seconds} s, a step every {periodMs} ms, each step writes all ten tags");
            await using Lanes lanes = await StartAsync();
            await DriveAsync(lanes, All, seconds, periodMs);
            lanes.PrintLatency();
            lanes.PrintLoad();
            lanes.Save("latency");
        }

        public async Task FastAsync(int seconds, int periodMs)
        {
            Header($"fast: {seconds} s, the counter changes every {periodMs} ms, nothing else changes");
            await using Lanes lanes = await StartAsync();
            await DriveAsync(lanes, CounterOnly, seconds, periodMs);
            lanes.PrintLatency();
            lanes.Save("fast");
        }

        public async Task IdleAsync(int seconds)
        {
            Header($"idle: {seconds} s, the counter changes once a second, nothing else changes");
            await using Lanes lanes = await StartAsync();
            await DriveAsync(lanes, CounterOnly, seconds, 1000);
            lanes.PrintLoad();
            lanes.Save("idle");
        }

        public async Task CutAsync(int cutSeconds)
        {
            const int before = 20, after = 30, periodMs = 200;
            Header($"cut: a step every {periodMs} ms with all ten tags; after {before} s every proxy freezes for {cutSeconds} s, then {after} s more");
            await using Lanes lanes = await StartAsync();

            long frozeAt = 0, thawedAt = 0;
            Task drive = DriveAsync(lanes, All, before + cutSeconds + after, periodMs);
            await Task.Delay(TimeSpan.FromSeconds(before));
            foreach (Lane lane in lanes.All) lane.Tap.Freeze();
            frozeAt = Stopwatch.GetTimestamp();
            Log.Write($"network frozen for {cutSeconds} s");
            await Task.Delay(TimeSpan.FromSeconds(cutSeconds));
            foreach (Lane lane in lanes.All) lane.Tap.Unfreeze();
            thawedAt = Stopwatch.GetTimestamp();
            Log.Write("network back");
            await drive;

            lanes.PrintCut(frozeAt, thawedAt);
            lanes.PrintLatency();
            lanes.Save("cut");
        }

        private static void Header(string text)
        {
            Log.Write(text);
        }

        /// <summary>Starts the proxies, connects the driver to every device, starts the readers and waits until each sees step 0.</summary>
        private async Task<Lanes> StartAsync()
        {
            var lanes = new Lanes(
            [
                new(new OpcUaDevice($"opc.tcp://{Host}:50000"), new OpcUaReader($"opc.tcp://{Host}:50001", publishingMs, samplingMs),
                    new TcpTap(50001, Host, 50000), new Recorder("OPC UA")),
                new(new MqttDevice(Host, 1883), new MqttReader(Host, 1884),
                    new TcpTap(1884, Host, 1883), new Recorder("MQTT Sparkplug B")),
                new(new ModbusDevice(new IPEndPoint(IPAddress.Loopback, 5020)), new ModbusReader(new IPEndPoint(IPAddress.Loopback, 5021), pollMs),
                    new TcpTap(5021, Host, 5020), new Recorder("Modbus TCP")),
                new(new EtherNetIpDevice($"{Host}:44818"), new EtherNetIpReader($"{Host}:44819", pollMs),
                    new TcpTap(44819, Host, 44818), new Recorder("EtherNet/IP")),
            ]);

            foreach (Lane lane in lanes.All)
            {
                await lane.Device.ConnectAsync(CancellationToken.None);
                await lane.Device.WriteAsync(0, All, CancellationToken.None); // step 0, the starting values
            }
            lanes.StartReaders();

            var deadline = Stopwatch.StartNew();
            while (lanes.All.Any(lane => !lane.Recorder.HasSeen(0)) && deadline.Elapsed < TimeSpan.FromSeconds(30))
            {
                await Task.Delay(100);
                // MQTT is the one protocol that does not keep a value: a reader that subscribed after the birth missed it.
                Lane mqtt = lanes.All[1];
                if (!mqtt.Recorder.HasSeen(0) && deadline.ElapsedMilliseconds % 2000 < 100)
                    await mqtt.Device.WriteAsync(0, All, CancellationToken.None);
            }
            foreach (Lane lane in lanes.All)
            {
                if (!lane.Recorder.HasSeen(0)) throw new InvalidOperationException($"{lane.Recorder.Protocol}: the reader never saw step 0");
                Log.Write($"{lane.Recorder.Protocol} reader ready: {lane.Reader.Note}");
            }

            foreach (Lane lane in lanes.All)
            {
                lane.Recorder.Reset();
                lane.Tap.ResetCounters();
            }
            lanes.StartMeasuring();
            return lanes;
        }

        private static async Task DriveAsync(Lanes lanes, IReadOnlyList<LineTag> tags, int seconds, int periodMs)
        {
            uint steps = (uint)(seconds * 1000 / periodMs);
            Log.Write("start");
            await Task.WhenAll(lanes.All.Select(lane => Task.Run(async () =>
            {
                // Each lane gets its own random delays. Without them every step would fall at the same point
                // of the readers' 100 ms poll cycle, and the polled protocols would show the same latency every time.
                var random = new Random(lane.Recorder.Protocol.GetHashCode());
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(periodMs));
                for (uint step = 1; step <= steps; step++)
                {
                    await timer.WaitForNextTickAsync();
                    if (periodMs >= 200) await Task.Delay(random.Next(0, periodMs / 2));
                    long before = Stopwatch.GetTimestamp();
                    try
                    {
                        await lane.Device.WriteAsync(step, tags, CancellationToken.None);
                        lane.Recorder.Written(step, before);
                    }
                    catch (Exception e)
                    {
                        Log.Write($"{lane.Recorder.Protocol} driver: step {step} not written: {e.Message}");
                    }
                }
            })));
            Log.Write("end");
            await Task.Delay(TimeSpan.FromSeconds(3)); // late values still count
        }

        private sealed class Lanes(IReadOnlyList<Lane> lanes) : IAsyncDisposable
        {
            private readonly CancellationTokenSource _stop = new();
            private readonly List<Task> _readers = [];
            private readonly long _startTicks = Stopwatch.GetTimestamp();
            private long _measureTicks;

            /// <summary>The load counts from here: after the readers are ready and the counters are reset.</summary>
            public void StartMeasuring() => _measureTicks = Stopwatch.GetTimestamp();

            public IReadOnlyList<Lane> All => lanes;

            public void StartReaders()
            {
                foreach (Lane lane in lanes)
                    _readers.Add(Task.Run(() => lane.Reader.RunAsync(lane.Recorder, _stop.Token)));
            }

            public void PrintLatency()
            {
                Console.WriteLine();
                Console.WriteLine("| Protocol | Steps written | Steps seen | Lost | Median, ms | p95, ms | Max, ms |");
                Console.WriteLine("|---|---:|---:|---:|---:|---:|---:|");
                foreach (Lane lane in lanes)
                {
                    (Dictionary<uint, long> written, Dictionary<uint, long> seen) = lane.Recorder.Snapshot();
                    List<double> latencies = [.. written
                        .Where(w => seen.ContainsKey(w.Key))
                        .Select(w => Clock.Ms(w.Value, seen[w.Key]))
                        .Order()];
                    int lost = written.Count - latencies.Count;
                    Console.WriteLine($"| {lane.Recorder.Protocol} | {written.Count} | {latencies.Count} | {lost} | " +
                                      $"{Percentile(latencies, 0.5):F1} | {Percentile(latencies, 0.95):F1} | {(latencies.Count > 0 ? latencies[^1] : double.NaN):F1} |");
                }
            }

            public void PrintLoad()
            {
                double seconds = Clock.Ms(_measureTicks, Stopwatch.GetTimestamp()) / 1000;
                Console.WriteLine();
                Console.WriteLine("| Protocol | Polls or messages per second | Bytes per second, reader to device | Bytes per second, device to reader |");
                Console.WriteLine("|---|---:|---:|---:|");
                foreach (Lane lane in lanes)
                    Console.WriteLine($"| {lane.Recorder.Protocol} | {lane.Recorder.Messages / seconds:F1} | " +
                                      $"{lane.Tap.BytesToDevice / seconds:F0} | {lane.Tap.BytesFromDevice / seconds:F0} |");
            }

            /// <summary>
            /// For each protocol: which steps written while the network was frozen arrived later, which never arrived,
            /// and how long after the network came back the reader saw the first step written after that moment.
            /// </summary>
            public void PrintCut(long frozeAt, long thawedAt)
            {
                Console.WriteLine();
                Console.WriteLine("| Protocol | Written during the freeze | Arrived after it | Never arrived | Back to live after, ms | Reconnects |");
                Console.WriteLine("|---|---:|---:|---:|---:|---:|");
                foreach (Lane lane in lanes)
                {
                    (Dictionary<uint, long> written, Dictionary<uint, long> seen) = lane.Recorder.Snapshot();
                    List<uint> during = [.. written.Where(w => w.Value >= frozeAt && w.Value < thawedAt).Select(w => w.Key)];
                    int arrived = during.Count(seen.ContainsKey);
                    long? live = written
                        .Where(w => w.Value >= thawedAt && seen.ContainsKey(w.Key))
                        .Select(w => (long?)seen[w.Key])
                        .Min();
                    string back = live is null ? "never" : Clock.Ms(thawedAt, live.Value).ToString("F0");
                    Console.WriteLine($"| {lane.Recorder.Protocol} | {during.Count} | {arrived} | {during.Count - arrived} | {back} | {lane.Recorder.Reconnects} |");
                }
            }

            /// <summary>Every written and every seen step, in milliseconds from the start of the run, for your own charts.</summary>
            public void Save(string name)
            {
                Directory.CreateDirectory("runs");
                string path = Path.Combine("runs", $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
                using var file = new StreamWriter(path);
                file.WriteLine("protocol,step,written_ms,seen_ms");
                foreach (Lane lane in lanes)
                {
                    (Dictionary<uint, long> written, Dictionary<uint, long> seen) = lane.Recorder.Snapshot();
                    foreach ((uint step, long ticks) in written.OrderBy(w => w.Key))
                        file.WriteLine($"{lane.Recorder.Protocol},{step},{Clock.Ms(_startTicks, ticks):F2}," +
                                       (seen.TryGetValue(step, out long s) ? Clock.Ms(_startTicks, s).ToString("F2") : ""));
                }
                Console.WriteLine();
                Log.Write($"saved {path}");
            }

            private static double Percentile(List<double> sorted, double p) =>
                sorted.Count == 0 ? double.NaN : sorted[(int)Math.Min(sorted.Count - 1, Math.Ceiling(p * sorted.Count) - 1)];

            public async ValueTask DisposeAsync()
            {
                _stop.Cancel();
                try { await Task.WhenAll(_readers).WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
                foreach (Lane lane in lanes)
                {
                    await lane.Device.DisposeAsync();
                    await lane.Tap.DisposeAsync();
                }
            }
        }
    }
}
