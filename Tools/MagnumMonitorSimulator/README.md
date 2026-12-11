# Magnum Monitor Simulator

Standalone console application for testing the AgOpenGPS Magnum Monitor serial protocol without a tractor, adapter board, or sensor wiring.

**Every value produced by this program is synthetic test data. It is not measured from a Case IH tractor and must never be treated as an actual engine, electrical, fuel, oil-pressure, or transmission reading.**

## Requirements

- Windows with .NET Framework 4.8.
- Visual Studio Build Tools or Visual Studio with MSBuild.
- A virtual null-modem COM-port pair, for example COM10 <-> COM11, created with a virtual serial-port utility such as com0com.

The two programs must use opposite ends of the virtual pair. For example, select COM10 in the AgOpenGPS Magnum Monitor and start this simulator on COM11. Do not try to open the same COM endpoint in both programs.

## Build

Open a Developer Command Prompt for Visual Studio and run:

```bat
msbuild Tools\MagnumMonitorSimulator\MagnumMonitorSimulator.csproj /p:Configuration=Release
```

The executable is created in:

```
Tools\MagnumMonitorSimulator\bin\Release\MagnumMonitorSimulator.exe
```

The simulator project is deliberately separate and is not added as a build dependency of the AgOpenGPS solution.

## Run

Start the simulator on its virtual COM endpoint:

```bat
MagnumMonitorSimulator.exe COM11
```

Then open AgOpenGPS, open **Field Tools -> Magnum Monitor**, select the other endpoint (for example COM10), and press **Połącz**.

The simulator accepts only a protocol-1 hello request identifying the sender as `agopengps`. It replies with the expected `magnum-monitor` device hello and then sends one telemetry JSON line per second. Requests from other device identities are ignored. Serial settings are 115200 baud, 8 data bits, no parity, 1 stop bit; DTR and RTS are disabled. Press Ctrl+C to stop.

## Scenarios

Normal changing values:

```bat
MagnumMonitorSimulator.exe COM11
```

Alarm test values:

```bat
MagnumMonitorSimulator.exe COM11 --scenario alarms
```

Handshake-only mode for stale-data watchdog testing:

```bat
MagnumMonitorSimulator.exe COM11 --scenario silent
```

The silent scenario completes the handshake but sends no telemetry frames. AgOpenGPS should remain serial-connected and then report that fresh data is missing after its three-second watchdog interval.

The alarm scenario repeatedly sends 110 °C coolant temperature, 11.5 V system voltage, and 8% fuel. To see the three visual alarms, enable the corresponding thresholds in the monitor and set limits that these values cross. The alarm thresholds are operator settings; the scenario does not assert OEM limits.

The simulator deliberately sends `oil_switch:false` as a raw contact state and `transmission_temp_c:null`. It does not interpret oil-switch polarity and does not fabricate a transmission-temperature sensor. Hydraulic-oil temperature is not part of this test protocol.

## What this validates

- Opening the monitor's COM connection.
- Protocol-1 hello handshake.
- Newline-delimited JSON telemetry parsing.
- Live value refresh and stale-data handling while frames are stopped.
- Visual alarm behavior when alarm options are enabled.
- CSV history, engine-runtime counter logic, and chart updates using synthetic samples.

It does **not** validate the tractor's sensor type, wiring, electrical levels, calibration, alarm thresholds, or the safety of connecting an interface to the original instrument cluster. Those require separate measurements and a properly designed, electrically isolated input stage.
