using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO.Ports;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace MagnumMonitorSimulator
{
    internal enum SimulationScenario
    {
        Normal,
        Alarms,
        Silent
    }

    internal static class Program
    {
        private const int BaudRate = 115200;
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        private static int Main(string[] args)
        {
            string portName = GetPortName(args);
            if (string.IsNullOrWhiteSpace(portName))
            {
                Console.Write("Port COM symulatora (druga strona pary wirtualnej): ");
                portName = Console.ReadLine();
            }

            if (string.IsNullOrWhiteSpace(portName))
            {
                Console.Error.WriteLine("Nie podano portu COM.");
                return 2;
            }

            SimulationScenario scenario = GetScenario(args);
            Console.WriteLine("Magnum Monitor Simulator - dane wyłącznie testowe");
            Console.WriteLine("Port: {0}, 115200 8-N-1, scenariusz: {1}", portName, scenario);
            Console.WriteLine("Symulator nie odczytuje ciągnika ani żadnych rzeczywistych czujników.");
            Console.WriteLine("Zatrzymanie: Ctrl+C.");

            using (var stop = new CancellationTokenSource())
            using (var handshake = new ManualResetEventSlim(false))
            using (var port = new SerialPort(portName, BaudRate, Parity.None, 8, StopBits.One))
            {
                port.NewLine = "\n";
                port.ReadTimeout = 500;
                port.WriteTimeout = 1000;
                port.Encoding = new UTF8Encoding(false);
                port.DtrEnable = false;
                port.RtsEnable = false;

                ConsoleCancelEventHandler cancelHandler = delegate(object sender, ConsoleCancelEventArgs eventArgs)
                {
                    eventArgs.Cancel = true;
                    stop.Cancel();
                };
                Console.CancelKeyPress += cancelHandler;

                try
                {
                    port.Open();
                    Console.WriteLine("Port otwarty. Oczekiwanie na handshake z AgOpenGPS...");

                    Task reader = Task.Run(() => ReadRequests(port, handshake, stop.Token));
                    RunTelemetry(port, handshake, stop.Token, scenario);

                    stop.Cancel();
                    try { port.Close(); }
                    catch { }

                    try { reader.Wait(1500); }
                    catch (AggregateException ex)
                    {
                        Console.WriteLine("Czytnik zakończony: {0}", ex.GetBaseException().Message);
                    }

                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Nie można uruchomić symulatora: " + ex.Message);
                    return 1;
                }
                finally
                {
                    Console.CancelKeyPress -= cancelHandler;
                    stop.Cancel();
                    try { if (port.IsOpen) port.Close(); }
                    catch { }
                }
            }
        }

        private static void ReadRequests(SerialPort port, ManualResetEventSlim handshake, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    string line = port.ReadLine();
                    Dictionary<string, object> message = Json.DeserializeObject(line.Trim()) as Dictionary<string, object>;
                    if (message == null)
                        continue;

                    object typeValue;
                    object deviceValue;
                    object protocolValue;
                    if (!message.TryGetValue("type", out typeValue) ||
                        !string.Equals(Convert.ToString(typeValue, CultureInfo.InvariantCulture), "hello", StringComparison.Ordinal) ||
                        !message.TryGetValue("device", out deviceValue) ||
                        !string.Equals(Convert.ToString(deviceValue, CultureInfo.InvariantCulture), "agopengps", StringComparison.Ordinal) ||
                        !message.TryGetValue("protocol", out protocolValue))
                        continue;

                    int protocol;
                    if (!int.TryParse(Convert.ToString(protocolValue, CultureInfo.InvariantCulture),
                        NumberStyles.Integer, CultureInfo.InvariantCulture, out protocol) || protocol != 1)
                    {
                        Console.WriteLine("Odebrano handshake z nieobsługiwaną wersją protokołu.");
                        continue;
                    }

                    WriteLine(port, "{\"type\":\"hello\",\"device\":\"magnum-monitor\",\"protocol\":1}");
                    if (!handshake.IsSet)
                        Console.WriteLine("Handshake protokołu 1 zakończony.");
                    handshake.Set();
                }
                catch (TimeoutException)
                {
                    // Periodic timeout lets the reader observe cancellation.
                }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested)
                        Console.WriteLine("Błąd odczytu COM: " + ex.Message);
                    break;
                }
            }
        }

        private static void RunTelemetry(SerialPort port, ManualResetEventSlim handshake,
            CancellationToken token, SimulationScenario scenario)
        {
            var clock = Stopwatch.StartNew();
            int sample = 0;

            while (!token.IsCancellationRequested)
            {
                if (handshake.IsSet && scenario != SimulationScenario.Silent)
                {
                    double seconds = clock.Elapsed.TotalSeconds;
                    int rpm;
                    double coolant;
                    double voltage;
                    double fuel;

                    if (scenario == SimulationScenario.Alarms)
                    {
                        rpm = 1500;
                        coolant = 110.0;
                        voltage = 11.5;
                        fuel = 8.0;
                    }
                    else
                    {
                        rpm = (int)Math.Round(1250.0 + 500.0 * Math.Sin(seconds / 12.0));
                        coolant = Math.Min(94.0, 72.0 + seconds * 0.12);
                        voltage = 14.0 + 0.12 * Math.Sin(seconds / 7.0);
                        fuel = 62.0;
                    }

                    string line = string.Format(CultureInfo.InvariantCulture,
                        "{{\"type\":\"telemetry\",\"rpm\":{0},\"engine_temp_c\":{1:0.0},\"battery_v\":{2:0.00},\"fuel_pct\":{3:0.0},\"oil_switch\":false,\"transmission_temp_c\":null}}",
                        rpm, coolant, voltage, fuel);

                    try
                    {
                        WriteLine(port, line);
                        sample++;
                        if (sample == 1 || sample % 10 == 0)
                            Console.WriteLine("Wysłano próbki: {0}; RPM={1}; silnik={2:0.0} °C; napięcie={3:0.00} V; paliwo={4:0.0}%",
                                sample, rpm, coolant, voltage, fuel);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("Błąd zapisu COM: " + ex.Message);
                        break;
                    }
                }

                if (token.WaitHandle.WaitOne(1000))
                    break;
            }
        }

        private static void WriteLine(SerialPort port, string line)
        {
            lock (port)
            {
                if (!port.IsOpen)
                    throw new InvalidOperationException("Port COM jest zamknięty.");
                port.WriteLine(line);
            }
        }

        private static string GetPortName(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith("--", StringComparison.Ordinal))
                    continue;
                return args[i];
            }
            return null;
        }

        private static SimulationScenario GetScenario(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (!string.Equals(args[i], "--scenario", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (string.Equals(args[i + 1], "alarms", StringComparison.OrdinalIgnoreCase))
                    return SimulationScenario.Alarms;
                if (string.Equals(args[i + 1], "silent", StringComparison.OrdinalIgnoreCase))
                    return SimulationScenario.Silent;
            }
            return SimulationScenario.Normal;
        }
    }
}
