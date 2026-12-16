# Results

All numbers below come from one run of each test on 2026-12-16.

**Machine:** a cloud VM, 4 vCPU Intel Xeon 2.3 GHz, 15 GB RAM, Ubuntu 24.04, .NET 10.0.116, Docker 29.10.1.
OPC PLC and Mosquitto ran in Docker. `ab_server` and the Modbus device ran as plain processes on the same VM,
because that VM could not build the two images. Everything talked over 127.0.0.1.

Settings for every run: OPC UA subscription with publishing 100 ms and sampling 100 ms (the server gave both),
MQTT QoS 0, Modbus TCP and EtherNet/IP polled every 100 ms.

## 1. Latency: a step every 500 ms, all ten tags change

`dotnet run -c Release --no-build -- latency 60 500`

| Protocol | Steps written | Steps seen | Lost | Median, ms | p95, ms | Max, ms |
|---|---:|---:|---:|---:|---:|---:|
| OPC UA | 120 | 120 | 0 | 55.1 | 97.8 | 101.8 |
| MQTT Sparkplug B | 120 | 120 | 0 | 0.7 | 1.3 | 2.1 |
| Modbus TCP | 120 | 120 | 0 | 48.7 | 91.9 | 97.0 |
| EtherNet/IP | 120 | 120 | 0 | 48.4 | 92.0 | 98.7 |

| Protocol | Polls or messages per second | Bytes per second, reader to device | Bytes per second, device to reader |
|---|---:|---:|---:|
| OPC UA | 1.9 | 214 | 516 |
| MQTT Sparkplug B | 1.9 | 0 | 384 |
| Modbus TCP | 10.0 | 120 | 429 |
| EtherNet/IP | 10.0 | 3760 | 2033 |

## 2. Fast changes: only the counter, every 20 ms

`dotnet run -c Release --no-build -- fast 30 20`

| Protocol | Steps written | Steps seen | Lost | Median, ms | p95, ms | Max, ms |
|---|---:|---:|---:|---:|---:|---:|
| OPC UA | 1500 | 600 | 900 | 25.9 | 96.9 | 99.4 |
| MQTT Sparkplug B | 1500 | 1500 | 0 | 0.5 | 0.9 | 4.7 |
| Modbus TCP | 1500 | 301 | 1199 | 8.8 | 13.0 | 90.1 |
| EtherNet/IP | 1500 | 305 | 1195 | 13.2 | 17.9 | 95.5 |

OPC PLC delivered about two values in each 100 ms publish, usually two steps next to each other.
The polled protocols see one value per poll.

## 3. Idle: the counter changes once a second

`dotnet run -c Release --no-build -- idle 60`

| Protocol | Polls or messages per second | Bytes per second, reader to device | Bytes per second, device to reader |
|---|---:|---:|---:|
| OPC UA | 0.9 | 196 | 194 |
| MQTT Sparkplug B | 0.9 | 0 | 59 |
| Modbus TCP | 10.0 | 120 | 430 |
| EtherNet/IP | 10.0 | 3832 | 2102 |

The OPC UA bytes include the publish requests and the client's keep-alive check.
EtherNet/IP sends ten separate tag reads per poll, one per tag.

## 4. Network freeze: 10 s in the middle of a run

`dotnet run -c Release --no-build -- cut 10`

A step every 200 ms with all ten tags. After 20 s every proxy stops passing data for 10 s without closing a socket.

| Protocol | Written during the freeze | Arrived after it | Never arrived | Back to live after, ms | Reconnects |
|---|---:|---:|---:|---:|---:|
| OPC UA | 50 | 0 | 50 | 154 | 1 |
| MQTT Sparkplug B | 50 | 50 | 0 | 45 | 0 |
| Modbus TCP | 50 | 1 | 49 | 90 | 3 |
| EtherNet/IP | 50 | 0 | 50 | 4400 | 1 |

"Back to live" is the time from the end of the freeze to the first step written after it that the reader saw.
MQTT kept its TCP connection, so the values held in the frozen proxy arrived late (up to 9.9 s), not lost.
The other three gave up on the connection, opened a new one, and carried on from the current value.
