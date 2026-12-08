using System;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;

namespace GPSSpeedometer
{
    internal sealed class SpeedometerForm : Form
    {
        private const int ListenPort = 15556;
        private readonly UdpClient receiver;
        private readonly Timer refreshTimer;
        private readonly Label speedLabel;
        private readonly Label statusLabel;
        private readonly CheckBox topMostCheck;
        private DateTime lastPacketUtc = DateTime.MinValue;
        private float speedKmh = float.NaN;
        private Point dragStart;
        private bool dragging;

        public SpeedometerForm()
        {
            Text = "GPS Speedometer";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(340, 170);
            BackColor = Color.FromArgb(24, 28, 34);
            ForeColor = Color.White;
            MaximizeBox = false;
            MinimizeBox = true;
            TopMost = true;

            speedLabel = new Label
            {
                Dock = DockStyle.Fill,
                Text = "--.-",
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI",  Fifty( Fifty(52)), FontStyle.Bold),
                ForeColor = Color.White
            };
            statusLabel = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 28,
                Text = "Oczekiwanie na GPS • AgIO / port 15556",
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.Silver,
                Font = new Font("Segoe UI", 9, FontStyle.Regular)
            };
            topMostCheck = new CheckBox
            {
                Text = "Zawsze na wierzchu",
                Checked = true,
                AutoSize = true,
                BackColor = BackColor,
                ForeColor = Color.Gainsboro,
                Location = new Point(10, 10)
            };
            topMostCheck.CheckedChanged += (s, e) => TopMost = topMostCheck.Checked;
            Controls.Add(speedLabel);
            Controls.Add(statusLabel);
            Controls.Add(topMostCheck);

            MouseDown += BeginDrag;
            MouseMove += DragWindow;
            MouseUp += EndDrag;
            speedLabel.MouseDown += BeginDrag;
            speedLabel.MouseMove += DragWindow;
            speedLabel.MouseUp += EndDrag;

            receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, ListenPort));
            receiver.Client.ReceiveTimeout = 1;
            refreshTimer = new Timer { Interval = 100 };
            refreshTimer.Tick += RefreshDisplay;
            refreshTimer.Start();
            FormClosed += (s, e) =>
            {
                refreshTimer.Stop();
                refreshTimer.Dispose();
                receiver.Close();
            };
        }

        private static float Fifty(float value) { return value; }

        private void RefreshDisplay(object sender, EventArgs e)
        {
            try
            {
                while (receiver.Available > 0)
                {
                    IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    byte[] packet = receiver.Receive(ref remote);
                    if (TryReadSpeed(packet, out float value))
                    {
                        speedKmh = value;
                        lastPacketUtc = DateTime.UtcNow;
                    }
                }
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }

            if (lastPacketUtc != DateTime.MinValue &&
                (DateTime.UtcNow - lastPacketUtc).TotalMilliseconds < 1800)
            {
                speedLabel.Text = speedKmh.ToString("0.0") + " km/h";
                statusLabel.Text = "GPS • dane odbierane z AgIO";
                statusLabel.ForeColor = Color.LightGreen;
            }
            else
            {
                speedLabel.Text = "--.-";
                statusLabel.Text = "Brak sygnału GPS • uruchom AgIO";
                statusLabel.ForeColor = Color.Orange;
            }
        }

        private static bool TryReadSpeed(byte[] packet, out float value)
        {
            value = float.NaN;
            if (packet == null || packet.Length != 57 ||
                packet[0] != 0x80 || packet[1] != 0x81 ||
                packet[2] != 0x7C || packet[3] != 0xD6 ||
                packet[4] != 0x33)
                return false;

            int checksum = 0;
            for (int i = 2; i < 57; i++) checksum += packet[i];
            if ((byte)checksum != packet[56]) return false;

            value = BitConverter.ToSingle(packet, 29);
            return !float.IsNaN(value) && !float.IsInfinity(value) &&
                   value >= 0 && value < 200;
        }

        private void BeginDrag(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            dragStart = e.Location;
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            Point screen = PointToScreen(e.Location);
            Location = new Point(screen.X - dragStart.X, screen.Y - dragStart.Y);
        }

        private void EndDrag(object sender, MouseEventArgs e) { dragging = false; }
    }
}
