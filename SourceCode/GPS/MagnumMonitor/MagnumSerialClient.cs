using System;
using System.IO.Ports;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AgOpenGPS.MagnumMonitor
{
    /// <summary>
    /// USB serial transport for the Magnum monitor adapter.
    /// It does not configure or electrically connect to any tractor sensor.
    /// </summary>
    internal sealed class MagnumSerialClient : IDisposable
    {
        private readonly object sync = new object();
        private SerialPort serialPort;
        private CancellationTokenSource cancellation;
        private bool handshakeComplete;
        private DateTime handshakeStartedUtc;
        private bool disposed;

        public event Action<bool, string> ConnectionChanged;
        public event Action<MagnumTelemetry> TelemetryReceived;
        public event Action<string> DiagnosticReceived;

        public bool IsConnected
        {
            get
            {
                lock (sync)
                    return serialPort != null && serialPort.IsOpen && handshakeComplete;
            }
        }

        public Task ConnectAsync(string portName)
        {
            if (string.IsNullOrWhiteSpace(portName))
                throw new ArgumentException("Nazwa portu COM jest wymagana.", "portName");

            return Task.Run(() => Connect(portName));
        }

        private void Connect(string portName)
        {
            SerialPort port;
            CancellationTokenSource tokenSource;

            lock (sync)
            {
                if (disposed)
                    throw new ObjectDisposedException("MagnumSerialClient");
                if (serialPort != null)
                    throw new InvalidOperationException("Połączenie jest już uruchomione.");

                port = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One)
                {
                    NewLine = "\n",
                    ReadTimeout = 500,
                    WriteTimeout = 1000,
                    Encoding = Encoding.UTF8,
                    DtrEnable = false,
                    RtsEnable = false
                };

                tokenSource = new CancellationTokenSource();
                serialPort = port;
                cancellation = tokenSource;
                handshakeComplete = false;
                handshakeStartedUtc = DateTime.UtcNow;
            }

            try
            {
                port.Open();
                port.WriteLine("{\"type\":\"hello\",\"device\":\"agopengps\",\"protocol\":1}");
                RaiseConnectionChanged(false, "Oczekiwanie na handshake urządzenia.");
                Task.Run(() => ReadLoop(port, tokenSource));
            }
            catch
            {
                lock (sync)
                {
                    if (ReferenceEquals(serialPort, port))
                    {
                        serialPort = null;
                        cancellation = null;
                    }
                }
                tokenSource.Cancel();
                tokenSource.Dispose();
                port.Dispose();
                throw;
            }
        }

        public void Disconnect()
        {
            SerialPort port;
            CancellationTokenSource tokenSource;

            lock (sync)
            {
                port = serialPort;
                tokenSource = cancellation;
                serialPort = null;
                cancellation = null;
                handshakeComplete = false;
            }

            if (tokenSource != null)
            {
                // ReadLoop disposes the token source when it exits. Disconnect can
                // race with that cleanup, so tolerate an already-disposed source.
                try { tokenSource.Cancel(); }
                catch (ObjectDisposedException) { }
            }

            if (port != null)
            {
                try { if (port.IsOpen) port.Close(); }
                catch { }
                port.Dispose();
            }

            RaiseConnectionChanged(false, "Rozłączono.");
        }

        private void ReadLoop(SerialPort port, CancellationTokenSource tokenSource)
        {
            CancellationToken token = tokenSource.Token;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    string line;
                    try
                    {
                        line = port.ReadLine();
                    }
                    catch (TimeoutException)
                    {
                        bool waitingForHandshake;
                        DateTime started;
                        lock (sync)
                        {
                            waitingForHandshake = !handshakeComplete;
                            started = handshakeStartedUtc;
                        }
                        if (waitingForHandshake && DateTime.UtcNow - started > TimeSpan.FromSeconds(8))
                        {
                            RaiseDiagnostic("Brak odpowiedzi handshake przez 8 sekund.");
                            break;
                        }
                        continue;
                    }

                    MagnumProtocolMessage message;
                    string error;
                    if (!MagnumTelemetryProtocol.TryParse(line.Trim(), out message, out error))
                    {
                        RaiseDiagnostic(error);
                        continue;
                    }

                    if (message.Type == "hello")
                    {
                        lock (sync)
                            handshakeComplete = true;
                        RaiseConnectionChanged(true, "Handshake OK, protokół 1.");
                        continue;
                    }

                    bool ready;
                    lock (sync)
                        ready = handshakeComplete;

                    if (!ready)
                    {
                        RaiseDiagnostic("Odrzucono telemetrię przed handshake.");
                        continue;
                    }

                    var handler = TelemetryReceived;
                    if (handler != null)
                        handler(message.Telemetry);
                }
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                    RaiseDiagnostic("Błąd portu szeregowego: " + ex.Message);
            }
            finally
            {
                bool wasCurrent;
                lock (sync)
                {
                    wasCurrent = ReferenceEquals(serialPort, port);
                    if (wasCurrent)
                    {
                        serialPort = null;
                        handshakeComplete = false;
                        cancellation = null;
                    }
                }

                try { if (port.IsOpen) port.Close(); }
                catch { }
                port.Dispose();

                tokenSource.Dispose();
                if (wasCurrent)
                    RaiseConnectionChanged(false, "Połączenie zakończone.");
            }
        }

        private void RaiseConnectionChanged(bool connected, string message)
        {
            var handler = ConnectionChanged;
            if (handler != null)
                handler(connected, message);
        }

        private void RaiseDiagnostic(string message)
        {
            var handler = DiagnosticReceived;
            if (handler != null)
                handler(message);
        }

        public void Dispose()
        {
            lock (sync)
            {
                if (disposed)
                    return;
                disposed = true;
            }
            Disconnect();
        }
    }
}