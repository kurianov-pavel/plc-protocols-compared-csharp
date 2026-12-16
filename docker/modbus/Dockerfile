# The Modbus TCP device: a small FluentModbus server, built from src/ModbusDevice.
# Build it from the repository root: docker build -f docker/modbus/Dockerfile -t compare-modbus .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
COPY nuget.config /src/
COPY src/ModbusDevice /src/src/ModbusDevice
WORKDIR /src/src/ModbusDevice
RUN dotnet publish -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
COPY --from=build /app /app
WORKDIR /app
EXPOSE 502
ENTRYPOINT ["dotnet", "ModbusDevice.dll", "502"]
