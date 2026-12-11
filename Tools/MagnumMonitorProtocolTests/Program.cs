using System;
using AgOpenGPS.MagnumMonitor;

namespace MagnumMonitorProtocolTests
{
    internal static class Program
    {
        private static int passed;
        private static int failed;

        private static int Main()
        {
            Check("valid handshake", "{\\"type\\":\\"hello\\",\\"device\\":\\"magnum-monitor\\",\\"protocol\\":1}", true);
            Check("reject unexpected device", "{\\"type\\":\\"hello\\",\\"device\\":\\"other-device\\",\\"protocol\\":1}", false);
            Check("reject unsupported protocol", "{\\"type\\":\\"hello\\",\\"device\\":\\"magnum-monitor\\",\\"protocol\\":2}", false);
            Check("valid telemetry", "{\\"type\\":\\"telemetry\\",\\"rpm\\":1500,\\"engine_temp_c\\":88.5,\\"battery_v\\":14.1,\\"fuel_pct\\":60,\\"oil_switch\\":false,\\"transmission_temp_c\\":null}", true);
            Check("reject rpm outside range", "{\\"type\\":\\"telemetry\\",\\"rpm\\":5000}", false);
            Check("reject temperature outside range", "{\\"type\\":\\"telemetry\\",\\"engine_temp_c\\":250}", false);
            Check("reject invalid oil switch type", "{\\"type\\":\\"telemetry\\",\\"oil_switch\\":\\"false\\"}", false);
            Check("reject unknown message type", "{\\"type\\":\\"command\\"}", false);
            Check("reject malformed JSON", "{not-json}", false);
            Check("reject empty message", "", false);
            Check("reject oversized message", new string('x', 4097), false);

            Console.WriteLine("Wynik testów protokołu Magnum: {0} zaliczonych, {1} niezaliczonych.", passed, failed);
            return failed == 0 ? 0 : 1;
        }

        private static void Check(string name, string input, bool expected)
        {
            MagnumProtocolMessage message;
            string error;
            bool actual = MagnumTelemetryProtocol.TryParse(input, out message, out error);
            if (actual == expected)
            {
                passed++;
                Console.WriteLine("[OK] " + name);
            }
            else
            {
                failed++;
                Console.Error.WriteLine("[BŁĄD] {0}: oczekiwano {1}, otrzymano {2}. {3}",
                    name, expected, actual, error ?? string.Empty);
            }
        }
    }
}
