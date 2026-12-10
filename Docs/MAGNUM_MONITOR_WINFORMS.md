# Magnum Monitor WinForms integration

## Current state

The first UI component is an isolated Windows Forms window:

- Source: `SourceCode/GPS/Forms/FormMagnumMonitor.cs`
- Type: `AgOpenGPS.Forms.FormMagnumMonitor`
- It is created programmatically and does not modify the main form designer.
- The window receives values through `UpdateTelemetry(...)`; it does not open a COM port or communicate with tractor electronics.
- Missing measurements are represented as em dashes, not zero.
- Oil pressure is shown as a switch state only. It is not a pressure measurement in bar.
- Hydraulic-oil temperature is intentionally not included: the Case IH Magnum 7230 (1994) discussed for this project has no confirmed factory hydraulic temperature sensor.

## Not connected yet

This form is not yet opened from AgOpenGPS and has no telemetry source. The following work remains:

1. Add a non-intrusive menu/button entry point in the main WinForms application.
2. Implement a transport client and lifecycle management without blocking the UI thread.
3. Connect validated telemetry to `UpdateTelemetry`.
4. Add explicit stale-data handling, configurable alarm thresholds and alarm acknowledgement.
5. Build and test on the user's exact AgOpenGPS 6.9.0 clean source tree before deployment.

## Base branch

This feature branch was created from `geoportal-6.8.6-clean` because the user's exact local 6.9.0 clean source tree is not currently present in the repository branches. It is a provisional development base, not a claim that it matches the user's installed version.
