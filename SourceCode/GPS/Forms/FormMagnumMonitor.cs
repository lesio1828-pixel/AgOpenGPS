using System;
using System.IO;
using System.Xml.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.IO.Ports;
using AgOpenGPS.MagnumMonitor;

namespace AgOpenGPS.Forms
{
    /// <summary>
    /// Standalone Magnum telemetry window with a USB serial client.
    /// It does not access tractor wiring directly; only the external adapter protocol is read.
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
        private readonly Label engineHoursValue;
        private double engineHours;
        private DateTime? previousEngineSampleUtc;
        private bool previousEngineWasRunning;
        private DateTime lastEngineHoursSaveUtc = DateTime.UtcNow;
        private const int EngineRunningRpmThreshold = 500;
        private readonly ComboBox portSelector;
        private readonly Button connectButton;
        private FormMagnumHistoryChart historyChart;
        private readonly MagnumSerialClient serialClient;
        private readonly System.Windows.Forms.Timer freshnessTimer;
        private readonly System.Windows.Forms.Timer reconnectTimer;
        private readonly CheckBox engineAlarmEnabled;
        private readonly NumericUpDown engineAlarmLimit;
        private readonly CheckBox voltageAlarmEnabled;
        private readonly NumericUpDown voltageAlarmLimit;
        private readonly CheckBox fuelAlarmEnabled;
        private readonly NumericUpDown fuelAlarmLimit;
        private readonly Label alarmStatus;
        private readonly Button acknowledgeAlarm;
        private bool alarmAcknowledged;
        private string currentAlarm;
        private DateTime? lastTelemetryReceivedUtc;
        private string reconnectPortName;
        private string preferredPortName;
        private bool refreshingPorts;
        private bool reconnectEnabled;
        private bool reconnectInProgress;
        private bool staleDataDisplayed;
        private bool hasReceivedTelemetry;

        public FormMagnumMonitor()
        {
            Text = "Magnum Monitor - Case IH";
            Name = "FormMagnumMonitor";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            MinimumSize = new Size(420, 360);
            Size = new Size(520, 440);
            BackColor = SystemColors.Control;
            ForeColor = SystemColors.ControlText;
            Font = new Font("Tahoma", 9.5F, FontStyle.Regular);

            serialClient = new MagnumSerialClient();
            serialClient.ConnectionChanged += SerialClient_ConnectionChanged;
            serialClient.TelemetryReceived += SerialClient_TelemetryReceived;
            serialClient.DiagnosticReceived += SerialClient_DiagnosticReceived;
            FormClosed += FormMagnumMonitor_FormClosed;
            freshnessTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            freshnessTimer.Tick += FreshnessTimer_Tick;
            freshnessTimer.Start();
            reconnectTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            reconnectTimer.Tick += ReconnectTimer_Tick;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 11,
                Padding = new Padding(14),
                BackColor = BackColor
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            for (int i = 0; i < 10; i++)
                root.RowStyles.Add(new RowStyle(SizeType.Percent, 10F));

            Controls.Add(root);

            var connectionPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 5, 0, 2),
                BackColor = BackColor
            };
            portSelector = new ComboBox { Width = 105, DropDownStyle = ComboBoxStyle.DropDownList };
            portSelector.SelectedIndexChanged += (sender, args) => { if (!refreshingPorts) SavePortSettings(); };
            connectButton = new Button { Text = "Połącz", Width = 90, Height = 30 };
            connectButton.Click += ConnectButton_Click;
            var refreshButton = new Button { Text = "Odśwież COM", Width = 105, Height = 30 };
            refreshButton.Click += (sender, args) => RefreshPorts();
            var chartButton = new Button { Text = "Wykres temp.", Width = 105, Height = 30 };
            chartButton.Click += (sender, args) => ShowHistoryChart();
            connectionPanel.Controls.Add(portSelector);
            connectionPanel.Controls.Add(connectButton);
            connectionPanel.Controls.Add(refreshButton);
            connectionPanel.Controls.Add(chartButton);
            root.Controls.Add(connectionPanel, 0, 0);
            root.SetColumnSpan(connectionPanel, 2);

            connectionValue = AddRow(root, 1, "POŁĄCZENIE", "Brak danych", true);
            rpmValue = AddRow(root, 2, "OBROTY SILNIKA", "— rpm", true);
            engineTempValue = AddRow(root, 3, "TEMPERATURA SILNIKA", "— °C", true);
            batteryValue = AddRow(root, 4, "NAPIĘCIE INSTALACJI", "— V", false);
            fuelValue = AddRow(root, 5, "POZIOM PALIWA", "— %", false);
            oilPressureValue = AddRow(root, 6, "STYK CIŚNIENIA OLEJU", "Nieznane", false);
            transmissionTempValue = AddRow(root, 7, "TEMPERATURA SKRZYNI", "— °C", false);
            lastUpdateValue = AddRow(root, 8, "OSTATNI ODCZYT", "—", false);
            engineHoursValue = AddRow(root, 9, "MOTOGODZINY (RPM > 500)", "0,00 h", false);
            var alarmPanel = new GroupBox { Text = "Alarmy (progi domyślnie wyłączone)", Dock = DockStyle.Fill, ForeColor = SystemColors.ControlText };
            var alarmLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 4, Padding = new Padding(6) };
            alarmLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52F));
            alarmLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
            alarmLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
            engineAlarmEnabled = new CheckBox { Text = "Temp. silnika >", Dock = DockStyle.Fill, ForeColor = SystemColors.ControlText };
            engineAlarmLimit = AlarmNumber(105, 50, 150, 0);
            voltageAlarmEnabled = new CheckBox { Text = "Napięcie <", Dock = DockStyle.Fill, ForeColor = SystemColors.ControlText };
            voltageAlarmLimit = AlarmNumber(12, 8, 16, 1);
            fuelAlarmEnabled = new CheckBox { Text = "Paliwo <", Dock = DockStyle.Fill, ForeColor = SystemColors.ControlText };
            fuelAlarmLimit = AlarmNumber(10, 0, 50, 0);
            alarmLayout.Controls.Add(engineAlarmEnabled, 0, 0); alarmLayout.Controls.Add(engineAlarmLimit, 1, 0); alarmLayout.Controls.Add(new Label { Text = "°C", ForeColor = SystemColors.GrayText, Dock = DockStyle.Fill }, 2, 0);
            alarmLayout.Controls.Add(voltageAlarmEnabled, 0, 1); alarmLayout.Controls.Add(voltageAlarmLimit, 1, 1); alarmLayout.Controls.Add(new Label { Text = "V", ForeColor = SystemColors.GrayText, Dock = DockStyle.Fill }, 2, 1);
            alarmLayout.Controls.Add(fuelAlarmEnabled, 0, 2); alarmLayout.Controls.Add(fuelAlarmLimit, 1, 2); alarmLayout.Controls.Add(new Label { Text = "%", ForeColor = SystemColors.GrayText, Dock = DockStyle.Fill }, 2, 2);
            alarmStatus = new Label { Text = "Brak aktywnego alarmu", Dock = DockStyle.Fill, ForeColor = SystemColors.GrayText, AutoEllipsis = true };
            acknowledgeAlarm = new Button { Text = "Potwierdź", Dock = DockStyle.Fill, Enabled = false };
            acknowledgeAlarm.Click += (sender, args) => { alarmAcknowledged = true; acknowledgeAlarm.Enabled = false; alarmStatus.Text = "Potwierdzono: " + currentAlarm; alarmStatus.ForeColor = SystemColors.ControlText; };
            alarmLayout.Controls.Add(alarmStatus, 0, 3); alarmLayout.SetColumnSpan(alarmStatus, 2); alarmLayout.Controls.Add(acknowledgeAlarm, 2, 3);
            alarmPanel.Controls.Add(alarmLayout);
            root.Controls.Add(alarmPanel, 0, 10); root.SetColumnSpan(alarmPanel, 2);
            engineAlarmEnabled.CheckedChanged += (sender, args) => EvaluateAlarms();
            voltageAlarmEnabled.CheckedChanged += (sender, args) => EvaluateAlarms();
            fuelAlarmEnabled.CheckedChanged += (sender, args) => EvaluateAlarms();
            engineAlarmLimit.ValueChanged += (sender, args) => EvaluateAlarms();
            voltageAlarmLimit.ValueChanged += (sender, args) => EvaluateAlarms();
            fuelAlarmLimit.ValueChanged += (sender, args) => EvaluateAlarms();
            LoadAlarmSettings();
            LoadEngineHours();
            engineAlarmEnabled.CheckedChanged += AlarmSettingsChanged;
            voltageAlarmEnabled.CheckedChanged += AlarmSettingsChanged;
            fuelAlarmEnabled.CheckedChanged += AlarmSettingsChanged;
            engineAlarmLimit.ValueChanged += AlarmSettingsChanged;
            voltageAlarmLimit.ValueChanged += AlarmSettingsChanged;
            fuelAlarmLimit.ValueChanged += AlarmSettingsChanged;
            LoadPortSettings();
            RefreshPorts();
            ApplyAgOpenControlStyle(this);
        }

        private static void ApplyAgOpenControlStyle(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                if (control is Button button)
                {
                    button.FlatStyle = FlatStyle.Flat;
                    button.FlatAppearance.BorderSize = 0;
                    button.FlatAppearance.MouseOverBackColor = SystemColors.ControlLight;
                    button.FlatAppearance.MouseDownBackColor = SystemColors.ControlDark;
                    button.BackColor = Color.Transparent;
                    button.ForeColor = SystemColors.ControlText;
                    button.Font = new Font("Tahoma", 9.5F, FontStyle.Bold);
                    button.UseVisualStyleBackColor = false;
                    button.Cursor = Cursors.Hand;
                }
                if (control.HasChildren) ApplyAgOpenControlStyle(control);
            }
        }

        private string PortSettingsPath
        {
            get { return Path.Combine(Application.UserAppDataPath, "MagnumMonitorPort.xml"); }
        }

        private void LoadPortSettings()
        {
            try
            {
                if (!File.Exists(PortSettingsPath))
                    return;
                XElement root = XElement.Load(PortSettingsPath);
                preferredPortName = ((string)root.Element("PortName") ?? string.Empty).Trim();
            }
            catch (Exception ex)
            {
                connectionValue.Text = "BŁĄD ODCZYTU PORTU COM: " + ex.Message;
                connectionValue.ForeColor = Color.Orange;
            }
        }

        private void SavePortSettings()
        {
            try
            {
                string selected = portSelector.SelectedItem as string;
                if (!string.IsNullOrWhiteSpace(selected))
                    preferredPortName = selected;
                if (string.IsNullOrWhiteSpace(preferredPortName))
                    return;
                Directory.CreateDirectory(Application.UserAppDataPath);
                new XElement("MagnumMonitorPort", new XElement("PortName", preferredPortName)).Save(PortSettingsPath);
            }
            catch (Exception ex)
            {
                if (!IsDisposed && connectionValue != null)
                {
                    connectionValue.Text = "BŁĄD ZAPISU PORTU COM: " + ex.Message;
                    connectionValue.ForeColor = Color.Orange;
                }
            }
        }

        private void ShowHistoryChart()
        {
            if (historyChart == null || historyChart.IsDisposed)
            {
                historyChart = new FormMagnumHistoryChart(TelemetryCsvPath);
                historyChart.Show(this);
            }
            else
            {
                historyChart.WindowState = FormWindowState.Normal;
                historyChart.BringToFront();
            }
        }

        private string EngineHoursPath
        {
            get { return Path.Combine(Application.UserAppDataPath, "MagnumMonitorEngineHours.xml"); }
        }

        private string TelemetryCsvPath
        {
            get { return Path.Combine(Application.UserAppDataPath, "MagnumMonitorTelemetry.csv"); }
        }

        private void LoadEngineHours()
        {
            try
            {
                string path = EngineHoursPath;
                if (!File.Exists(path)) return;
                XElement root = XElement.Load(path);
                double stored;
                if (double.TryParse((string)root.Element("Hours"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out stored) &&
                    !double.IsNaN(stored) && !double.IsInfinity(stored) && stored >= 0)
                    engineHours = stored;
                engineHoursValue.Text = engineHours.ToString("0.00", System.Globalization.CultureInfo.CurrentCulture) + " h";
            }
            catch (Exception ex)
            {
                connectionValue.Text = "BŁĄD ODCZYTU MOTOGODZIN: " + ex.Message;
                connectionValue.ForeColor = Color.Orange;
            }
        }

        private void UpdateEngineHours(MagnumTelemetry telemetry)
        {
            bool running = telemetry.EngineRpm.HasValue && telemetry.EngineRpm.Value >= EngineRunningRpmThreshold;
            DateTime sampleUtc = telemetry.ReceivedAtUtc;
            if (previousEngineSampleUtc.HasValue && previousEngineWasRunning && running)
            {
                double seconds = (sampleUtc - previousEngineSampleUtc.Value).TotalSeconds;
                // Only count short, continuous telemetry intervals; gaps are not assumed to be engine runtime.
                if (seconds > 0 && seconds <= 3.0)
                    engineHours += seconds / 3600.0;
            }
            previousEngineSampleUtc = sampleUtc;
            previousEngineWasRunning = running;
            engineHoursValue.Text = engineHours.ToString("0.00", System.Globalization.CultureInfo.CurrentCulture) + " h";
            if ((DateTime.UtcNow - lastEngineHoursSaveUtc).TotalMinutes >= 1)
                SaveEngineHours();
        }

        private void SaveEngineHours()
        {
            try
            {
                Directory.CreateDirectory(Application.UserAppDataPath);
                new XElement("MagnumMonitorEngineHours",
                    new XElement("Hours", engineHours.ToString("R", System.Globalization.CultureInfo.InvariantCulture)))
                    .Save(EngineHoursPath);
                lastEngineHoursSaveUtc = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                if (!IsDisposed && connectionValue != null)
                {
                    connectionValue.Text = "BŁĄD ZAPISU MOTOGODZIN: " + ex.Message;
                    connectionValue.ForeColor = Color.Orange;
                }
            }
        }

        private void AppendTelemetryCsv(MagnumTelemetry telemetry)
        {
            try
            {
                string path = TelemetryCsvPath;
                Directory.CreateDirectory(Application.UserAppDataPath);
                bool writeHeader = !File.Exists(path) || new FileInfo(path).Length == 0;
                using (var writer = new StreamWriter(path, true, System.Text.Encoding.UTF8))
                {
                    if (writeHeader)
                        writer.WriteLine("timestamp_utc,rpm,engine_temp_c,battery_v,fuel_pct,oil_switch,transmission_temp_c");
                    writer.WriteLine(string.Join(",", Csv(telemetry.ReceivedAtUtc.ToString("o", System.Globalization.CultureInfo.InvariantCulture)),
                        Csv(telemetry.EngineRpm.HasValue ? telemetry.EngineRpm.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : null),
                        Csv(telemetry.EngineTemperatureC.HasValue ? telemetry.EngineTemperatureC.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : null),
                        Csv(telemetry.BatteryVoltage.HasValue ? telemetry.BatteryVoltage.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : null),
                        Csv(telemetry.FuelLevelPercent.HasValue ? telemetry.FuelLevelPercent.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : null),
                        Csv(telemetry.OilPressureSwitchOn.HasValue ? telemetry.OilPressureSwitchOn.Value.ToString() : null),
                        Csv(telemetry.TransmissionTemperatureC.HasValue ? telemetry.TransmissionTemperatureC.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : null)));
                }
            }
            catch (Exception ex)
            {
                connectionValue.Text = "BŁĄD ZAPISU HISTORII: " + ex.Message;
                connectionValue.ForeColor = Color.Orange;
            }
        }

        private static string Csv(string value)
        {
            if (value == null) return string.Empty;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private string AlarmSettingsPath
        {
            get { return Path.Combine(Application.UserAppDataPath, "MagnumMonitorAlarms.xml"); }
        }

        private void LoadAlarmSettings()
        {
            try
            {
                string path = AlarmSettingsPath;
                if (!File.Exists(path)) return;
                XElement root = XElement.Load(path);
                decimal number;
                bool enabled;
                if (bool.TryParse((string)root.Element("EngineEnabled"), out enabled)) engineAlarmEnabled.Checked = enabled;
                if (decimal.TryParse((string)root.Element("EngineLimit"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out number) && number >= engineAlarmLimit.Minimum && number <= engineAlarmLimit.Maximum) engineAlarmLimit.Value = number;
                if (bool.TryParse((string)root.Element("VoltageEnabled"), out enabled)) voltageAlarmEnabled.Checked = enabled;
                if (decimal.TryParse((string)root.Element("VoltageLimit"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out number) && number >= voltageAlarmLimit.Minimum && number <= voltageAlarmLimit.Maximum) voltageAlarmLimit.Value = number;
                if (bool.TryParse((string)root.Element("FuelEnabled"), out enabled)) fuelAlarmEnabled.Checked = enabled;
                if (decimal.TryParse((string)root.Element("FuelLimit"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out number) && number >= fuelAlarmLimit.Minimum && number <= fuelAlarmLimit.Maximum) fuelAlarmLimit.Value = number;
            }
            catch (Exception ex)
            {
                alarmStatus.Text = "Nie udało się odczytać ustawień alarmów: " + ex.Message;
                alarmStatus.ForeColor = Color.Orange;
            }
        }

        private void AlarmSettingsChanged(object sender, EventArgs e)
        {
            SaveAlarmSettings();
            EvaluateAlarms();
        }

        private void SaveAlarmSettings()
        {
            try
            {
                string path = AlarmSettingsPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                new XElement("MagnumMonitorAlarms",
                    new XElement("EngineEnabled", engineAlarmEnabled.Checked),
                    new XElement("EngineLimit", engineAlarmLimit.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    new XElement("VoltageEnabled", voltageAlarmEnabled.Checked),
                    new XElement("VoltageLimit", voltageAlarmLimit.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    new XElement("FuelEnabled", fuelAlarmEnabled.Checked),
                    new XElement("FuelLimit", fuelAlarmLimit.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                    .Save(path);
            }
            catch (Exception ex)
            {
                alarmStatus.Text = "Nie udało się zapisać ustawień alarmów: " + ex.Message;
                alarmStatus.ForeColor = Color.Orange;
            }
        }

        private static Label AddRow(TableLayoutPanel panel, int row, string caption, string initialValue, bool prominent)
        {
            var name = new Label
            {
                Text = caption,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = SystemColors.GrayText,
                Font = new Font("Segoe UI", prominent ? 9F : 8F, FontStyle.Bold),
                AutoEllipsis = true
            };

            var value = new Label
            {
                Text = initialValue,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = SystemColors.ControlText,
                Font = new Font("Segoe UI", prominent ? 17F : 13F, FontStyle.Bold),
                AutoEllipsis = true
            };

            panel.Controls.Add(name, 0, row);
            panel.Controls.Add(value, 1, row);
            return value;
        }


        private static NumericUpDown AlarmNumber(decimal value, decimal min, decimal max, int decimals)
        {
            return new NumericUpDown { Minimum = min, Maximum = max, Value = value, DecimalPlaces = decimals, Increment = decimals == 0 ? 1 : 0.1M, Dock = DockStyle.Fill };
        }

        private void EvaluateAlarms()
        {
            if (!hasReceivedTelemetry || staleDataDisplayed) return;
            string next = null;
            double value;
            if (engineAlarmEnabled.Checked && double.TryParse(engineTempValue.Text.Replace(" °C", "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value) && value > (double)engineAlarmLimit.Value) next = "WYSOKA TEMPERATURA SILNIKA";
            if (next == null && voltageAlarmEnabled.Checked && double.TryParse(batteryValue.Text.Replace(" V", "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value) && value < (double)voltageAlarmLimit.Value) next = "NISKIE NAPIĘCIE INSTALACJI";
            if (next == null && fuelAlarmEnabled.Checked && double.TryParse(fuelValue.Text.Replace(" %", "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value) && value < (double)fuelAlarmLimit.Value) next = "NISKI POZIOM PALIWA";
            if (next == null) { currentAlarm = null; alarmAcknowledged = false; alarmStatus.Text = "Brak aktywnego alarmu"; alarmStatus.ForeColor = SystemColors.GrayText; acknowledgeAlarm.Enabled = false; return; }
            if (currentAlarm != next) { currentAlarm = next; alarmAcknowledged = false; }
            alarmStatus.Text = (alarmAcknowledged ? "Potwierdzono: " : "ALARM: ") + currentAlarm;
            alarmStatus.ForeColor = alarmAcknowledged ? Color.Gold : Color.OrangeRed;
            acknowledgeAlarm.Enabled = !alarmAcknowledged;
        }
        private void RefreshPorts()
        {
            string selected = portSelector.SelectedItem as string;
            refreshingPorts = true;
            try
            {
                portSelector.Items.Clear();
                string[] ports = SerialPort.GetPortNames();
                Array.Sort(ports, StringComparer.OrdinalIgnoreCase);
                portSelector.Items.AddRange(ports);
                if (!string.IsNullOrEmpty(preferredPortName) && portSelector.Items.Contains(preferredPortName))
                    portSelector.SelectedItem = preferredPortName;
                else if (!string.IsNullOrEmpty(selected) && portSelector.Items.Contains(selected))
                    portSelector.SelectedItem = selected;
                else if (portSelector.Items.Count > 0)
                    portSelector.SelectedIndex = 0;
            }
            finally
            {
                refreshingPorts = false;
            }
        }

        private async void ConnectButton_Click(object sender, EventArgs e)
        {
            if (reconnectTimer.Enabled && !serialClient.IsConnected)
            {
                reconnectEnabled = false;
                reconnectTimer.Stop();
                reconnectPortName = null;
                connectButton.Text = "Połącz";
                connectButton.Enabled = true;
                connectionValue.Text = "AUTOMATYCZNE ŁĄCZENIE ZATRZYMANE";
                connectionValue.ForeColor = SystemColors.GrayText;
                return;
            }

            if (serialClient.IsConnected)
            {
                reconnectEnabled = false;
                reconnectTimer.Stop();
                reconnectPortName = null;
                serialClient.Disconnect();
                connectButton.Text = "Połącz";
                connectButton.Enabled = true;
                UpdateTelemetry(false, null, null, null, null, null, null, null);
                return;
            }

            string portName = portSelector.SelectedItem as string;
            if (string.IsNullOrEmpty(portName))
            {
                MessageBox.Show(this, "Nie wykryto portu COM. Podłącz adapter USB i odśwież listę.",
                    "Magnum Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            preferredPortName = portName;
            SavePortSettings();
            reconnectPortName = portName;
            reconnectEnabled = true;
            reconnectTimer.Stop();
            await TryConnectAsync(false);
        }

        private async void ReconnectTimer_Tick(object sender, EventArgs e)
        {
            reconnectTimer.Stop();
            if (!reconnectEnabled || reconnectInProgress || IsDisposed)
                return;

            await TryConnectAsync(true);
        }

        private async System.Threading.Tasks.Task TryConnectAsync(bool automatic)
        {
            if (!reconnectEnabled || reconnectInProgress || string.IsNullOrEmpty(reconnectPortName))
                return;

            reconnectInProgress = true;
            connectButton.Enabled = false;
            connectButton.Text = automatic ? "Ponowne łączenie..." : "Łączenie...";
            try
            {
                await serialClient.ConnectAsync(reconnectPortName);
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    connectionValue.Text = "COM NIEDOSTĘPNY: " + ex.Message;
                    connectionValue.ForeColor = Color.Orange;
                }
                ScheduleReconnect();
            }
            finally
            {
                reconnectInProgress = false;
            }
        }

        private void ScheduleReconnect()
        {
            if (!reconnectEnabled || IsDisposed)
                return;

            reconnectTimer.Stop();
            reconnectTimer.Start();
            connectButton.Enabled = true;
            connectButton.Text = "Anuluj ponawianie";
        }

        private void SerialClient_ConnectionChanged(bool connected, string message)
        {
            if (IsDisposed)
                return;
            if (InvokeRequired)
            {
                TryBeginInvoke(new Action<bool, string>(SerialClient_ConnectionChanged), connected, message);
                return;
            }

            if (connected)
            {
                lastTelemetryReceivedUtc = DateTime.UtcNow;
                staleDataDisplayed = false;
                hasReceivedTelemetry = false;
            }
            else
            {
                lastTelemetryReceivedUtc = null;
                staleDataDisplayed = false;
                hasReceivedTelemetry = false;
            }
            connectionValue.Text = connected ? "POŁĄCZONO - OCZEKIWANIE NA DANE" : message.ToUpperInvariant();
            connectionValue.ForeColor = connected ? Color.LightGreen : Color.OrangeRed;
            bool waiting = !connected && message.StartsWith("Oczekiwanie", StringComparison.OrdinalIgnoreCase);
            connectButton.Text = connected ? "Rozłącz" : (waiting ? "Oczekiwanie..." : "Połącz");
            connectButton.Enabled = !waiting;
            if (!connected && !waiting)
            {
                UpdateTelemetry(false, null, null, null, null, null, null, null);
                alarmStatus.Text = "BRAK POŁĄCZENIA - ALARMY WSTRZYMANE";
                alarmStatus.ForeColor = Color.Orange;
                acknowledgeAlarm.Enabled = false;
                currentAlarm = null;
                alarmAcknowledged = false;
                if (reconnectEnabled)
                    ScheduleReconnect();
            }
        }

        private void SerialClient_TelemetryReceived(MagnumTelemetry telemetry)
        {
            if (telemetry == null || IsDisposed)
                return;

            if (InvokeRequired)
            {
                TryBeginInvoke(new Action<MagnumTelemetry>(SerialClient_TelemetryReceived), telemetry);
                return;
            }

            lastTelemetryReceivedUtc = telemetry.ReceivedAtUtc;
            staleDataDisplayed = false;
            UpdateEngineHours(telemetry);
            AppendTelemetryCsv(telemetry);
            hasReceivedTelemetry = true;
            UpdateTelemetry(true, telemetry.EngineRpm, telemetry.EngineTemperatureC,
                telemetry.BatteryVoltage, telemetry.FuelLevelPercent,
                telemetry.OilPressureSwitchOn, telemetry.TransmissionTemperatureC,
                telemetry.ReceivedAtUtc);
            EvaluateAlarms();
        }

        private void SerialClient_DiagnosticReceived(string message)
        {
            if (IsDisposed)
                return;
            if (InvokeRequired)
            {
                TryBeginInvoke(new Action<string>(SerialClient_DiagnosticReceived), message);
                return;
            }
            connectionValue.Text = "BŁĄD DANYCH: " + message;
            connectionValue.ForeColor = Color.Orange;
        }

        private void FreshnessTimer_Tick(object sender, EventArgs e)
        {
            if (!serialClient.IsConnected || !lastTelemetryReceivedUtc.HasValue)
                return;

            TimeSpan dataAge = DateTime.UtcNow - lastTelemetryReceivedUtc.Value;
            if (dataAge > TimeSpan.FromSeconds(10))
            {
                // A live COM handle without telemetry is not a healthy connection.
                // Drop it so the normal reconnect path can reopen the adapter.
                connectionValue.Text = "BRAK DANYCH OD 10 S - PONAWIANIE POŁĄCZENIA";
                connectionValue.ForeColor = Color.Orange;
                serialClient.Disconnect();
                return;
            }

            if (dataAge > TimeSpan.FromSeconds(3) && !staleDataDisplayed)
            {
                staleDataDisplayed = true;
                connectionValue.Text = "POŁĄCZONO - BRAK ŚWIEŻYCH DANYCH";
                connectionValue.ForeColor = Color.Orange;
                rpmValue.Text = "— rpm";
                engineTempValue.Text = "— °C";
                batteryValue.Text = "— V";
                fuelValue.Text = "— %";
                oilPressureValue.Text = "BRAK ŚWIEŻEGO ODCZYTU";
                oilPressureValue.ForeColor = Color.Orange;
                transmissionTempValue.Text = "— °C";
                lastUpdateValue.Text = hasReceivedTelemetry
                    ? lastTelemetryReceivedUtc.Value.ToLocalTime().ToString("HH:mm:ss") + " (STARE)"
                    : "BRAK PIERWSZEGO ODCZYTU";
                alarmStatus.Text = "BRAK ŚWIEŻYCH DANYCH - ALARMY WSTRZYMANE";
                alarmStatus.ForeColor = Color.Orange;
                acknowledgeAlarm.Enabled = false;
            }
        }

        // Serial callbacks can arrive while the form is closing. BeginInvoke throws
        // when the native window handle has already been destroyed; drop late updates.
        private bool TryBeginInvoke(Delegate callback, params object[] args)
        {
            if (IsDisposed || Disposing || !IsHandleCreated)
                return false;

            try
            {
                BeginInvoke(callback, args);
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private void FormMagnumMonitor_FormClosed(object sender, FormClosedEventArgs e)
        {
            reconnectEnabled = false;
            reconnectTimer.Stop();
            SaveAlarmSettings();
            SavePortSettings();
            SaveEngineHours();
            if (historyChart != null && !historyChart.IsDisposed) historyChart.Close();
            reconnectTimer.Dispose();
            freshnessTimer.Stop();
            freshnessTimer.Dispose();
            serialClient.Dispose();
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
                TryBeginInvoke(new Action(() => UpdateTelemetry(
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
                ? (oilPressureSwitchOn.Value ? "STYK AKTYWNY" : "STYK NIEAKTYWNY")
                : "BRAK ODCZYTU";
            oilPressureValue.ForeColor = !oilPressureSwitchOn.HasValue
                ? Color.Silver
                : Color.White;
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
