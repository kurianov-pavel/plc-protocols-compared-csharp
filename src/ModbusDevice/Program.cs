using System.Net;
using FluentModbus;

// A Modbus TCP device for the test: 17 holding registers that hold the ten Line 3 tags.
// It has no program of its own. Bench writes the values over Modbus, the same way it writes them to the other simulators,
// and reads them back over Modbus through a counting proxy.
//
// Usage: ModbusDevice [port]   (default 502)

int port = args.Length > 0 ? int.Parse(args[0]) : 502;

// isAsynchronous: true lets the server answer requests as they arrive, without a polling loop of its own.
using var server = new ModbusTcpServer(isAsynchronous: true)
{
    // Lets every client stay connected. The default closes a client that is silent for a minute.
    ConnectionTimeout = TimeSpan.FromDays(1)
};
server.Start(new IPEndPoint(IPAddress.Any, port));
Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} Modbus TCP device listening on port {port}");

var stop = new TaskCompletionSource();
AppDomain.CurrentDomain.ProcessExit += (_, _) => stop.TrySetResult();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.TrySetResult(); };
await stop.Task;
