# Magnum Monitor WinForms integration

## Current state

The first UI component is an isolated Windows Forms window:

- Source: `SourceCode/GPS/Forms/FormMagnumMonitor.cs`
- Type: `AgOpenGPS.Forms.FormMagnumMonitor`
- It is created programmatically and does not modify the main form designer.
- The window receives validated telemetry through the serial client and displays it through `UpdateTelemetry(...)`.
- Missing measurements are represented as em dashes, not zero.
- Oil pressure is shown as a switch state only. It is not a pressure measurement in bar.
- Hydraulic-oil temperature is intentionally not included: the Case IH Magnum 7230 (1994) discussed for this project has no confirmed factory hydraulic temperature sensor.

## Main-window integration

The form is now available from the existing File menu as **Magnum Monitor**. This adds a menu item only; it does not add controls to the main toolbar or change the speedometer layout.

- Repeated menu selections bring the existing monitor window to the foreground instead of opening duplicates.
- The monitor is owned by `FormGPS` and is explicitly closed during the main application's shutdown sequence.
- The form remains a standalone window; its USB serial client is owned by the monitor window and does not change the main toolbar or speedometer.

## Remaining work

1. Build the AgOpenGPS solution and standalone simulator on Windows/.NET Framework 4.8; perform an end-to-end virtual-COM test.
2. Confirm the tractor's real sensor signals and safe electrical interface before connecting any hardware.
3. Build and test on the user's exact AgOpenGPS 6.9.0 clean source tree before deployment.
4. Consider optional audible alarms and an alarm event history only after validating the signal behavior.

## Base branch

This feature branch was created from `geoportal-6.8.6-clean` because the user's exact local 6.9.0 clean source tree is not currently present in the repository branches. It is a provisional development base, not a claim that it matches the user's installed version.


## USB serial transport and protocol decoder

The first transport layer is now present under `SourceCode/GPS/MagnumMonitor/`:

- `MagnumSerialClient.cs` opens a selected COM port at 115200 baud, 8-N-1.
- `MagnumTelemetryProtocol.cs` decodes newline-delimited JSON and validates measurement ranges.
- The serial client sends a protocol-1 hello request and does not forward telemetry until a protocol-1 hello response is received.
- The WinForms window provides COM-port selection and connects the serial client to the display.
- A one-second UI watchdog marks telemetry stale after 3 seconds without a valid frame, clears the displayed measurements, and distinguishes a live serial connection from fresh sensor data.
- Port reading runs on a worker task; the WinForms thread is not used for blocking serial reads.
- DTR and RTS are disabled to avoid intentionally toggling common USB adapter reset lines.

### Protocol 1 message contract

Device hello response:

```json
{"type":"hello","device":"magnum-monitor","protocol":1}
```

Telemetry line:

```json
{"type":"telemetry","rpm":1850,"engine_temp_c":88.5,"battery_v":14.1,"fuel_pct":62,"oil_switch":true,"transmission_temp_c":null}
```

Each JSON object must occupy one line terminated by LF. Decimal values use a dot. The accepted measurement keys are:

| Key | Meaning | Accepted range |
|---|---|---:|
| `rpm` | Engine speed | 0–4000 rpm |
| `engine_temp_c` | Engine coolant temperature | -40–200 °C |
| `battery_v` | Electrical system voltage | 0–40 V |
| `fuel_pct` | Fuel level | 0–100% |
| `oil_switch` | Oil pressure switch state | true / false |
| `transmission_temp_c` | Transmission temperature, only if a real sensor is installed | -40–200 °C |

Missing or null measurements remain unavailable; they are not converted to zero. Hydraulic-oil temperature is not part of this protocol because no factory sensor has been confirmed on this tractor.

**Important:** this is the software-side protocol contract, not verified firmware. No ESP32 has been connected and no physical sensor signal has been tested. The serial transport is connected to the monitor window's COM-port controls. Hardware validation remains outstanding.


### WinForms connection controls

The monitor window lists available COM ports, refreshes the list, and opens the selected port at 115200 baud. The connect control remains pending until protocol-1 handshake succeeds. If the device does not answer within 8 seconds, the reader reports a diagnostic and closes the connection.

Telemetry is forwarded to the monitor labels. A one-second watchdog marks data stale after 3 seconds without a valid telemetry frame; it clears numeric values rather than leaving old values displayed as current. This also detects the case where the serial handshake succeeds but the adapter never sends its first telemetry frame. Closing the monitor closes the serial connection. The oil-pressure input is deliberately shown as **active/inactive contact state**; its electrical polarity has not been measured, so the UI does not infer that an active contact means safe oil pressure.

After an unexpected COM/USB disconnect or a failed COM open, the monitor retries the remembered port every 5 seconds and repeats the protocol handshake. An explicit user disconnect disables retries; closing the monitor also stops the retry timer. If the adapter is unplugged, the monitor waits and retries without repeatedly showing modal error dialogs. The standalone simulator added below can be used to exercise the software-side handshake, telemetry, and stale-data paths. A physical adapter is still required to validate real USB hardware behavior and sensor inputs.


### Configurable alarm thresholds

The monitor includes three operator-configurable thresholds, all disabled by default:

- Engine coolant temperature: alarm when the measured value is above the selected limit (initial display value 105 °C).
- Electrical system voltage: alarm when the measured value is below the selected limit (initial display value 12.0 V).
- Fuel level: alarm when the measured value is below the selected limit (initial display value 10%).

The initial numbers are editable examples, not verified Case IH factory alarm specifications. The operator must enable a threshold deliberately. The alarm is visual and latched until the condition clears; the **Potwierdź** control acknowledges the current alarm without hiding an ongoing condition. If telemetry becomes stale, alarm evaluation is suspended and the status explicitly reports that fresh data is missing. Thresholds and enable/disable choices are saved to `MagnumMonitorAlarms.xml` under the application's per-user `Application.UserAppDataPath`. Values are loaded when the monitor opens and saved whenever an operator changes a threshold or enable checkbox, and again when the window closes. Invalid or out-of-range stored values are ignored; if the file cannot be read or written, the monitor reports the issue in the alarm status line.

No oil-pressure alarm is inferred from the switch contact because its electrical polarity and fail-safe behavior have not been verified. No hydraulic temperature alarm is present.


### Engine runtime counter and telemetry history

The monitor now displays a cumulative engine-runtime counter and appends valid telemetry frames to a CSV history file:

- `MagnumMonitorEngineHours.xml` stores the accumulated hours under the per-user `Application.UserAppDataPath`.
- `MagnumMonitorTelemetry.csv` stores UTC timestamp, RPM, coolant temperature, battery voltage, fuel percentage, oil-switch state, and optional transmission temperature. Unavailable measurements are empty CSV fields.
- Runtime is accumulated only across consecutive telemetry samples for which RPM is at least 500 and the interval between samples is no more than 3 seconds. Gaps are deliberately not counted.
- The 500 RPM threshold is a provisional software heuristic, not a verified Case IH factory threshold. It must be checked against the actual engine idle/start behavior before relying on the displayed hour total. The counter is not an OEM-certified hour meter.
- The accumulated value is saved at least once per minute while telemetry is arriving and when the monitor closes.
- CSV logging starts when valid telemetry arrives; it does not fabricate values while disconnected or when measurements are missing.

The CSV file is written continuously to the per-user application data folder and can be opened in Excel. The history window provides selectable plots for the recorded parameters and an **Eksport CSV** control. Export creates a copy at a location chosen by the operator, using a snapshot of the bytes present when export starts, so the monitor can continue appending to the source file.


### Live engine temperature history chart

The monitor's connection row includes a **Wykres temp.** control. It opens a separate WinForms chart window without changing the AgOpenGPS main toolbar or speedometer. The chart reads `MagnumMonitorTelemetry.csv`, plots valid coolant-temperature samples against their UTC timestamps, and refreshes every five seconds. It displays up to the latest 500 valid temperature samples. Missing temperature values are skipped rather than plotted as zero. The chart can be open while the monitor continues appending to the CSV file; the reader allows shared access. Closing the monitor also closes the chart window.

The history chart also plots engine RPM as a second line using a separate right-hand vertical axis (rpm), while coolant temperature remains on the left-hand axis (°C). Both series use the same time axis, so the operator can compare warm-up and engine-speed changes without mixing units. The CSV reader supports quoted fields and escaped quotation marks and skips missing or out-of-range values. On initial open it reads at most the last 8 MB of the history file, starting at the next complete line; subsequent five-second refreshes process only newly appended complete rows. It retains up to 500 points per parameter in memory and re-reads an unfinished final row on the next refresh rather than parsing a partial CSV record. This avoids repeatedly scanning the full lifetime CSV file while the monitor runs. The **Eksport CSV** control creates a separate copy of the complete history up to the start of the export operation; the live history file remains in use by the monitor.


### Selectable telemetry history views

The history window now has a parameter selector with four views: engine coolant temperature together with RPM (dual axis), electrical-system voltage (V), fuel level (%), and transmission temperature (°C). Each series is read from the existing CSV columns; missing and out-of-range values are omitted. Each parameter retains up to 500 most recent valid samples in the chart. The voltage, fuel, and transmission views are selectable even if the corresponding optional sensor is not installed; in that case the chart reports no samples rather than inventing a value. Transmission temperature remains optional and must be provided by a real sensor/input.



### Standalone serial protocol simulator

A separate console application is now present under `Tools/MagnumMonitorSimulator/`:

- `MagnumMonitorSimulator.csproj` targets .NET Framework 4.8 and is independent of the AgOpenGPS solution.
- `Program.cs` opens a selected COM port at 115200 baud, waits for AgOpenGPS to send the protocol-1 hello request, returns the expected device hello, and then transmits one JSON telemetry line per second.
- `README.md` documents the build command, virtual null-modem COM-port setup, monitor connection steps, and test scenarios.

Run with `MagnumMonitorSimulator.exe COM11` for changing synthetic readings, `MagnumMonitorSimulator.exe COM11 --scenario alarms` to repeatedly send 110 °C coolant temperature, 11.5 V, and 8% fuel, or `MagnumMonitorSimulator.exe COM11 --scenario silent` to complete the handshake but send no telemetry. Silent mode checks that the monitor remains serial-connected while its three-second watchdog changes the status to missing fresh data. To test the three visual alarms, the corresponding alarm options must be enabled in the monitor with limits crossed by the alarm-scenario values. The test deliberately reports the oil contact as a raw false state and keeps transmission temperature null.

For a virtual pair such as COM10 <-> COM11, run the simulator on one endpoint and select the other endpoint in the AgOpenGPS monitor. Both processes must not attempt to open the same COM endpoint.

**Validation status:**
- GitHub Actions run [#48756979280](https://github.com/lesio1828-pixel/AgOpenGPS/actions/runs/48756979280) completed successfully on Windows. The existing AgOpenGPS workflow completed its Build, Test, Publish, and Upload artifact steps.
- GitHub Actions run [#48756978796](https://github.com/lesio1828-pixel/AgOpenGPS/actions/runs/48756978796) completed successfully. The dedicated Windows workflow restored and built the complete `AgOpenGPS.sln`, built the standalone simulator, and verified its EXE.
- The AgOpenGPS publish artifact was downloaded and its ZIP contents checked. It contains `AgOpenGPS.exe` and the supporting application files.
- No live virtual-COM session has yet been run. All simulator values are synthetic; CI cannot establish sensor compatibility, electrical safety, or calibration on the Magnum 7230.

**Base-version note:** this feature branch was created from the repository's `geoportal-6.8.6-clean` branch as a provisional base. It is not yet verified as identical to the user's local AgOpenGPS 6.9.0 clean source tree. Before merging or deploying into that local installation, compare against the exact 6.9.0 source.
