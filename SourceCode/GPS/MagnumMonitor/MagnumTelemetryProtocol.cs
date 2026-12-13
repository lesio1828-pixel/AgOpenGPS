using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace AgOpenGPS.MagnumMonitor
{
    internal sealed class MagnumTelemetry
    {
        public int? EngineRpm { get; set; }
        public double? EngineTemperatureC { get; set; }
        public double? BatteryVoltage { get; set; }
        public double? FuelLevelPercent { get; set; }
        public bool? OilPressureSwitchOn { get; set; }
        public double? TransmissionTemperatureC { get; set; }
        public DateTime ReceivedAtUtc { get; set; }
    }

    internal sealed class MagnumProtocolMessage
    {
        public string Type { get; set; }
        public string Device { get; set; }
        public int Protocol { get; set; }
        public MagnumTelemetry Telemetry { get; set; }
    }

    /// <summary>
    /// Decoder for the newline-delimited JSON protocol used by the Magnum USB adapter.
    /// Accepted messages: hello from the expected device (protocol 1) and telemetry.
    /// </summary>
    internal static class MagnumTelemetryProtocol
    {
        private const int MaximumLineLength = 4096;
        private const string ExpectedDevice = "magnum-monitor";
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();

        public static bool TryParse(string line, out MagnumProtocolMessage message, out string error)
        {
            message = null;
            error = null;

            if (string.IsNullOrWhiteSpace(line) || line.Length > MaximumLineLength)
            {
                error = "Pusta wiadomość albo przekroczony limit długości.";
                return false;
            }

            try
            {
                var values = Serializer.DeserializeObject(line) as Dictionary<string, object>;
                if (values == null || !values.ContainsKey("type"))
                {
                    error = "Wiadomość JSON nie zawiera pola type.";
                    return false;
                }

                string type = Convert.ToString(values["type"], CultureInfo.InvariantCulture);
                if (string.Equals(type, "hello", StringComparison.Ordinal))
                {
                    int protocol;
                    if (!TryGetInt(values, "protocol", out protocol) || protocol != 1)
                    {
                        error = "Nieobsługiwana wersja protokołu.";
                        return false;
                    }

                    string device = GetString(values, "device");
                    if (!string.Equals(device, ExpectedDevice, StringComparison.Ordinal))
                    {
                        error = "Nieprawidłowa identyfikacja urządzenia. Oczekiwano magnum-monitor.";
                        return false;
                    }

                    message = new MagnumProtocolMessage
                    {
                        Type = type,
                        Device = device,
                        Protocol = protocol
                    };
                    return true;
                }

                if (!string.Equals(type, "telemetry", StringComparison.Ordinal))
                {
                    error = "Nieznany typ wiadomości.";
                    return false;
                }

                var telemetry = new MagnumTelemetry
                {
                    ReceivedAtUtc = DateTime.UtcNow
                };

                if (!TryGetNullableInt(values, "rpm", 0, 4000, out var rpm) ||
                    !TryGetNullableDouble(values, "engine_temp_c", -40, 200, out var engineTemp) ||
                    !TryGetNullableDouble(values, "battery_v", 0, 40, out var battery) ||
                    !TryGetNullableDouble(values, "fuel_pct", 0, 100, out var fuel) ||
                    !TryGetNullableDouble(values, "transmission_temp_c", -40, 200, out var transmissionTemp))
                {
                    error = "Wartość telemetrii jest poza zakresem albo ma nieprawidłowy format.";
                    return false;
                }

                telemetry.EngineRpm = rpm;
                telemetry.EngineTemperatureC = engineTemp;
                telemetry.BatteryVoltage = battery;
                telemetry.FuelLevelPercent = fuel;
                telemetry.TransmissionTemperatureC = transmissionTemp;

                object oilValue;
                if (values.TryGetValue("oil_switch", out oilValue))
                {
                    if (!(oilValue is bool))
                    {
                        error = "Pole oil_switch musi mieć wartość true albo false.";
                        return false;
                    }
                    telemetry.OilPressureSwitchOn = (bool)oilValue;
                }

                message = new MagnumProtocolMessage
                {
                    Type = type,
                    Telemetry = telemetry
                };
                return true;
            }
            catch (Exception ex)
            {
                error = "Błąd odczytu JSON: " + ex.Message;
                return false;
            }
        }

        private static string GetString(Dictionary<string, object> values, string key)
        {
            object value;
            return values.TryGetValue(key, out value)
                ? Convert.ToString(value, CultureInfo.InvariantCulture)
                : null;
        }

        private static bool TryGetInt(Dictionary<string, object> values, string key, out int result)
        {
            result = 0;
            object value;
            return values.TryGetValue(key, out value) &&
                int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
        }

        private static bool TryGetNullableInt(Dictionary<string, object> values, string key,
            int minimum, int maximum, out int? result)
        {
            result = null;
            object value;
            if (!values.TryGetValue(key, out value) || value == null)
                return true;

            int parsed;
            if (!int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ||
                parsed < minimum || parsed > maximum)
                return false;

            result = parsed;
            return true;
        }

        private static bool TryGetNullableDouble(Dictionary<string, object> values, string key,
            double minimum, double maximum, out double? result)
        {
            result = null;
            object value;
            if (!values.TryGetValue(key, out value) || value == null)
                return true;

            double parsed;
            if (!double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ||
                double.IsNaN(parsed) || double.IsInfinity(parsed) ||
                parsed < minimum || parsed > maximum)
                return false;

            result = parsed;
            return true;
        }
    }
}