# One PLC, four protocols: OPC UA, MQTT, Modbus TCP and EtherNet/IP in C#

One C# program reads the same ten tags of a bottling line over four industrial protocols, at the same time,
from four free simulators in Docker. It measures what each protocol costs: how late a change arrives,
what gets lost, how many bytes go over the wire, and what happens when the network stops for a while.

This is the last sample of a series. The earlier ones go deeper into each protocol:
[OPC UA polling vs subscriptions](https://github.com/kurianov-pavel/opcua-polling-vs-subscriptions),
[Allen-Bradley tags over EtherNet/IP](https://github.com/kurianov-pavel/allen-bradley-tags-csharp),
[an MCP server for OPC UA](https://github.com/kurianov-pavel/opcua-mcp-server-csharp) and
[an OPC UA to MQTT bridge with Sparkplug B](https://github.com/kurianov-pavel/opcua-mqtt-sparkplug-bridge-csharp).

## How the test works

![The test setup: one program, four devices, a counting proxy in front of each](images/architecture.png)

- **Four devices, one line.** Each simulator holds the same ten Line 3 tags under its own addressing
  (see the table below). None of them runs a program: `Bench` plays the PLC and writes the values.
- **A counter in every step.** Each step of the driver writes the next number into `Filler/BottlesFilled`,
  so a reader can tell a late value from a lost one. Latency is the time from the start of the write
  to the moment the reader's code sees the new number. Driver and readers run in one process and share one clock.
- **Each protocol read the way it is meant to be read.** OPC UA with a subscription, MQTT with a Sparkplug B
  subscription, Modbus TCP and EtherNet/IP with a poll every 100 ms.
- **A proxy in front of every device.** The readers go through a small TCP proxy that counts the bytes
  in both directions, and can freeze: it stops passing anything on without closing a socket,
  the way a network looks when a cable is pulled somewhere in the middle.

| Tag | OPC UA node (ns=3) | Sparkplug B alias | Modbus holding registers | Logix tag |
|---|---|---:|---|---|
| Conveyor/Running | Line3.Conveyor.Running | 1 | 0 (0 or 1) | Conveyor_Running (DINT) |
| Conveyor/Speed | Line3.Conveyor.Speed | 2 | 1-2 (float) | Conveyor_Speed (REAL) |
| Conveyor/MotorTemperature | Line3.Conveyor.MotorTemperature | 3 | 3-4 (float) | Conveyor_MotorTemperature (REAL) |
| Filler/BottlesFilled | Line3.Filler.BottlesFilled | 4 | 5-6 (UInt32) | Filler_BottlesFilled (DINT) |
| Filler/Pressure | Line3.Filler.Pressure | 5 | 7-8 (float) | Filler_Pressure (REAL) |
| Filler/TankTemperature | Line3.Filler.TankTemperature | 6 | 9-10 (float) | Filler_TankTemperature (REAL) |
| Capper/Torque | Line3.Capper.Torque | 7 | 11-12 (float) | Capper_Torque (REAL) |
| Capper/Rejects | Line3.Capper.Rejects | 8 | 13-14 (UInt32) | Capper_Rejects (DINT) |
| Capper/AlarmActive | Line3.Capper.AlarmActive | 9 | 15 (0 or 1) | Capper_AlarmActive (DINT) |
| State | Line3.State | 10 | 16 (0 Stopped, 1 Starting, 2 Running) | Line_State (DINT) |

Floats and counts in Modbus take two registers, high word first.

## What you need

- .NET 10 SDK
- Docker (Docker Desktop on Windows)

| Part | Version | Used for |
|---|---|---|
| [Microsoft OPC PLC](https://github.com/Azure-Samples/iot-edge-opc-plc) | 2.15.16 | OPC UA device, tags in `docker/plc/line3.json` |
| [Eclipse Mosquitto](https://mosquitto.org/) | 2.1.4 | MQTT broker, `set_tcp_nodelay true` |
| `FluentModbus` | 5.3.2 | Modbus TCP device (`src/ModbusDevice`) and client |
| `ab_server` from [libplctag](https://github.com/libplctag/libplctag) | 2.7.2 | EtherNet/IP device, a simulated ControlLogix |
| `libplctag` (.NET wrapper) | 1.5.2 | EtherNet/IP client |
| `OPCFoundation.NetStandard.Opc.Ua.Client` | 2.0.2 | OPC UA client |
| `MQTTnet` | 5.2.0.1603 | MQTT client |
| `Google.Protobuf` | 3.36.2 | Sparkplug B payloads |

`proto/sparkplug_b.proto` is the Sparkplug B payload definition from [Eclipse Tahu](https://github.com/eclipse-tahu/tahu), licensed under EPL-2.0.

## Run it

Start the four devices. The first build takes a few minutes, because `ab_server` is compiled from source:

```bash
docker compose up -d --build
```

Build the code:

```bash
dotnet build -c Release
```

Then run the tests from `src/Bench`:

```bash
dotnet run -c Release --no-build -- latency 60 500   # a step every 500 ms, all ten tags change
dotnet run -c Release --no-build -- fast 30 20       # only the counter, every 20 ms: faster than the reads
dotnet run -c Release --no-build -- idle 60          # only the counter, once a second: the cost of asking
dotnet run -c Release --no-build -- cut 10           # the network freezes for 10 s in the middle of a run
```

Options: `--poll <ms>` for Modbus TCP and EtherNet/IP (default 100),
`--publishing <ms>` and `--sampling <ms>` for the OPC UA subscription (default 100 and 100).
Each run prints Markdown tables and saves every written and seen step to `src/Bench/runs/<test>-<time>.csv`.

A run starts like this:

```
15:07:48.969 latency: 20 s, a step every 500 ms, each step writes all ten tags
15:07:52.523 OPC UA reader ready: asked for publishing 100 ms and sampling 100 ms, the server gives 100 ms and 100 ms
15:07:52.523 MQTT Sparkplug B reader ready: QoS 0, clean session, keep-alive 10 s
15:07:52.523 Modbus TCP reader ready: one read of 17 registers every 100 ms
15:07:52.523 EtherNet/IP reader ready: ten tag reads every 100 ms, timeout 2 s
15:07:52.524 start
```

## Results

See [results.md](results.md) for every number and the machine it ran on.

![Latency per protocol](images/latency.png)

![Fast changes and idle load](images/fast-and-idle.png)

![A 10 s network freeze](images/freeze.png)

The pictures are drawn by `images/src/draw.py` from the numbers in results.md (`pip install cairosvg`, then `python images/src/draw.py`).

## The projects

| Path | What it is |
|---|---|
| `docker-compose.yml` | The four devices |
| `docker/` | One folder per device image |
| `src/Bench` | The driver, the four readers, the counting proxy and the reports |
| `images/` | The pictures in this README and their source |
| `src/ModbusDevice` | A Modbus TCP server with 17 holding registers, for the Modbus image |
| `src/Bench/runs/` | The raw CSV of every run (not in git) |

## Not covered

- Real hardware and a real network. Everything runs on one PC, so the numbers compare protocols, not cables.
- Security. OPC UA runs without encryption and MQTT without TLS or passwords. Fine for a local test only.
- PROFINET, S7 and EtherCAT. They need hardware or paid tools.
- Many clients. There is one reader per protocol.
- MQTT here is a device that speaks Sparkplug B itself. A PLC that only speaks OPC UA needs a bridge in between,
  which adds its own delay (see the bridge sample above).

Remove the containers when you are done:

```bash
docker compose down
```
