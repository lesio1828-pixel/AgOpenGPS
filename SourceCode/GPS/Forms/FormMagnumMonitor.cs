using System;
using System.Drawing;
using System.Windows.Forms;

namespace AgOpenGPS.Forms
{
    /// <summary>
    /// Standalone Magnum telemetry window.
    /// The transport layer will call UpdateTelemetry; this form does not access
    /// tractor wiring or open serial ports itself.
    /// </summary>
    public sealed class FormMagnumMonitor : Form
    {
        private readonly Label connectionValue;
        private readonly Label rpmValue;
        private readonly Label engineTempValue;
        private readonly Label batteryValue;
        private readonly Label fuelValue;
        private readonly Label oilPressureValue;
        private readonly Label transmissionTempValue;
        private readonly Label lastUpdateValue;

        public FormMagnumMonitor()
        {
            Text = "Magnum Monitor - Case IH";
            Name = "FormMagnumMonitor";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            MinimumSize = new Size(420, 360);
            Size = new Size(520, 440);
            BackColor = Color.FromArgb(25, 29, 34);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 10F, FontStyle.Regular);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 8,
                Padding = new Padding(14),
                BackColor = BackColor
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48F));
            for (int i = 0; i < 8; i++)
                root.RowStyles.Add(new RowStyle(SizeType.Percent, 12.5F));

            Controls.Add(root);

            connectionValue = AddRow(root, 0, "POŁĄCZENIE", "Brak danych", true);
            rpmValue = AddRow(root, 1, "OBROTY SILNIKA", "— rpm", true);
            engineTempValue = AddRow(root, 2, "TEMPERATURA SILNIKA", "— °C", true);
            batteryValue = AddRow(root, 3, "NAPIĘCIE INSTALACJI", "— V", false);
            fuelValue = AddRow(root, 4, "POZIOM PALIWA", "— %", false);
            oilPressureValue = AddRow(root, 5, "CIŚNIENIE OLEJU", "Nieznane", false);
            transmissionTempValue = AddRow(root, 6, "TEMPERATURA SKRZYNI", "— °C", false);
            lastUpdateValue = AddRow(root, 7, "OSTATNI ODCZYT", "—", false);
        }

        private static Label AddRow(TableLayoutPanel panel, int row, string caption, string initialValue, bool prominent)
        {
            var name = new Label
            {
                Text = caption,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.Silver,
                Font = new Font("Segoe UI", prominent ? 9F : 8F, FontStyle.Bold),
                AutoEllipsis = true
            };

            var value = new Label
            {
                Text = initialValue,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", prominent ? 17F : 13F, FontStyle.Bold),
                AutoEllipsis = true
            };

            panel.Controls.Add(name, 0, row);
            panel.Controls.Add(value, 1, row);
            return value;
        }

        /// <summary>
        /// Updates visible values. Null means unavailable; it is never displayed as zero.
        /// Call from any thread.
        /// </summary>
        public void UpdateTelemetry(
            bool connected,
            int? engineRpm,
            double? engineTemperatureC,
            double? batteryVoltage,
            double? fuelLevelPercent,
            bool? oilPressureSwitchOn,
            double? transmissionTemperatureC,
            DateTime? receivedAtUtc)
        {
            if (IsDisposed)
                return;

            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => UpdateTelemetry(
                    connected, engineRpm, engineTemperatureC, batteryVoltage,
                    fuelLevelPercent, oilPressureSwitchOn, transmissionTemperatureC,
                    receivedAtUtc)));
                return;
            }

            connectionValue.Text = connected ? "POŁĄCZONO" : "BRAK POŁĄCZENIA";
            connectionValue.ForeColor = connected ? Color.LightGreen : Color.OrangeRed;
            rpmValue.Text = Format(engineRpm, " rpm");
            engineTempValue.Text = Format(engineTemperatureC, " °C", "0.0");
            batteryValue.Text = Format(batteryVoltage, " V", "0.0");
            fuelValue.Text = Format(fuelLevelPercent, " %", "0");
            oilPressureValue.Text = oilPressureSwitchOn.HasValue
                ? (oilPressureSwitchOn.Value ? "STAN PRAWIDŁOWY" : "OSTRZEŻENIE")
                : "BRAK ODCZYTU";
            oilPressureValue.ForeColor = !oilPressureSwitchOn.HasValue
                ? Color.Silver
                : (oilPressureSwitchOn.Value ? Color.LightGreen : Color.OrangeRed);
            transmissionTempValue.Text = Format(transmissionTemperatureC, " °C", "0.0");
            lastUpdateValue.Text = receivedAtUtc.HasValue
                ? receivedAtUtc.Value.ToLocalTime().ToString("HH:mm:ss")
                : "—";
        }

        private static string Format(int? value, string suffix)
        {
            return value.HasValue ? value.Value.ToString("N0") + suffix : "—";
        }

        private static string Format(double? value, string suffix, string format)
        {
            return value.HasValue ? value.Value.ToString(format) + suffix : "—";
        }
    }
}
