using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

namespace AgOpenGPS.Forms
{
    /// <summary>
    /// Selectable telemetry history chart. Reads the monitor CSV with shared access
    /// because the monitor appends to it while this window is open.
    /// </summary>
    internal sealed class FormMagnumHistoryChart : Form
    {
        private const long MaximumInitialHistoryBytes = 8L * 1024L * 1024L;
        private const int MaximumPointsPerSeries = 500;

        private readonly string csvPath;
        private readonly Chart historyChart;
        private readonly Label statusLabel;
        private readonly ComboBox parameterSelector;
        private readonly System.Windows.Forms.Timer refreshTimer;

        // Keep only the points needed by the chart. After the initial bounded read,
        // refreshes process only newly appended complete CSV lines.
        private readonly Queue<DataPoint> temperatures = new Queue<DataPoint>();
        private readonly Queue<DataPoint> rpms = new Queue<DataPoint>();
        private readonly Queue<DataPoint> voltages = new Queue<DataPoint>();
        private readonly Queue<DataPoint> fuels = new Queue<DataPoint>();
        private readonly Queue<DataPoint> transmissionTemperatures = new Queue<DataPoint>();
        private long lastReadPosition;
        private bool historyInitialized;

        public FormMagnumHistoryChart(string historyPath)
        {
            csvPath = historyPath;
            Text = "Magnum Monitor - wykresy historii";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(920, 520);
            MinimumSize = new Size(640, 380);

            var selectorPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 48,
                BackColor = Color.FromArgb(35, 40, 46),
                Padding = new Padding(10, 8, 10, 6)
            };
            var selectorLabel = new Label
            {
                Text = "Wyświetlany parametr:",
                AutoSize = true,
                ForeColor = Color.Gainsboro,
                Location = new Point(10, 15)
            };
            parameterSelector = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 250,
                Location = new Point(155, 10),
                BackColor = Color.FromArgb(48, 54, 61),
                ForeColor = Color.White
            };
            parameterSelector.Items.AddRange(new object[]
            {
                "Temperatura silnika + obroty",
                "Napięcie instalacji [V]",
                "Poziom paliwa [%]",
                "Temperatura skrzyni [°C]"
            });
            parameterSelector.SelectedIndex = 0;
            parameterSelector.SelectedIndexChanged += (sender, args) => ApplySelectedView();
            var exportButton = new Button
            {
                Text = "Eksport CSV",
                Width = 105,
                Height = 28,
                Location = new Point(415, 9)
            };
            exportButton.Click += (sender, args) => ExportCsv();
            selectorPanel.Controls.Add(selectorLabel);
            selectorPanel.Controls.Add(parameterSelector);
            selectorPanel.Controls.Add(exportButton);

            historyChart = new Chart { Dock = DockStyle.Fill, BackColor = Color.FromArgb(25, 29, 34) };
            var area = new ChartArea("History") { BackColor = Color.FromArgb(25, 29, 34) };
            area.AxisX.LabelStyle.ForeColor = Color.Gainsboro;
            area.AxisX.LabelStyle.Format = "HH:mm:ss";
            area.AxisX.LineColor = Color.Silver;
            area.AxisX.MajorGrid.LineColor = Color.FromArgb(65, 70, 76);
            area.AxisY.LabelStyle.ForeColor = Color.Gainsboro;
            area.AxisY.LineColor = Color.Orange;
            area.AxisY.MajorGrid.LineColor = Color.FromArgb(65, 70, 76);
            area.AxisY.IsStartedFromZero = false;
            area.AxisY2.Enabled = AxisEnabled.True;
            area.AxisY2.LabelStyle.ForeColor = Color.DeepSkyBlue;
            area.AxisY2.LineColor = Color.DeepSkyBlue;
            area.AxisY2.MajorGrid.Enabled = false;
            area.AxisY2.IsStartedFromZero = true;
            historyChart.ChartAreas.Add(area);

            AddSeries("Temperatura silnika", Color.Orange, AxisType.Primary);
            AddSeries("Obroty silnika", Color.DeepSkyBlue, AxisType.Secondary);
            AddSeries("Napięcie instalacji", Color.LightGreen, AxisType.Primary);
            AddSeries("Poziom paliwa", Color.Gold, AxisType.Primary);
            AddSeries("Temperatura skrzyni", Color.MediumOrchid, AxisType.Primary);
            historyChart.Legends.Add(new Legend
            {
                ForeColor = Color.Gainsboro,
                BackColor = Color.FromArgb(25, 29, 34)
            });

            statusLabel = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 28,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 0, 0),
                BackColor = Color.FromArgb(35, 40, 46),
                ForeColor = Color.Gainsboro
            };

            Controls.Add(historyChart);
            Controls.Add(statusLabel);
            Controls.Add(selectorPanel);

            refreshTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            refreshTimer.Tick += (sender, args) => RefreshHistory();
            FormClosed += (sender, args) => refreshTimer.Stop();
            ApplySelectedView();
            RefreshHistory();
            refreshTimer.Start();
        }

        private void AddSeries(string name, Color color, AxisType axis)
        {
            historyChart.Series.Add(new Series(name)
            {
                ChartType = SeriesChartType.Line,
                ChartArea = "History",
                XValueType = ChartValueType.DateTime,
                YValueType = ChartValueType.Double,
                BorderWidth = 2,
                Color = color,
                YAxisType = axis,
                Enabled = false
            });
        }

        private void ApplySelectedView()
        {
            string selected = Convert.ToString(parameterSelector.SelectedItem, CultureInfo.InvariantCulture);
            foreach (Series series in historyChart.Series)
                series.Enabled = false;

            ChartArea area = historyChart.ChartAreas["History"];
            area.AxisY2.Enabled = AxisEnabled.False;
            area.AxisY2.Title = string.Empty;

            if (selected == "Temperatura silnika + obroty")
            {
                historyChart.Series["Temperatura silnika"].Enabled = true;
                historyChart.Series["Obroty silnika"].Enabled = true;
                area.AxisY.Title = "Temperatura silnika [°C]";
                area.AxisY.TitleForeColor = Color.Orange;
                area.AxisY2.Enabled = AxisEnabled.True;
                area.AxisY2.Title = "Obroty [rpm]";
                area.AxisY2.TitleForeColor = Color.DeepSkyBlue;
            }
            else if (selected == "Napięcie instalacji [V]")
            {
                historyChart.Series["Napięcie instalacji"].Enabled = true;
                area.AxisY.Title = "Napięcie [V]";
                area.AxisY.TitleForeColor = Color.LightGreen;
            }
            else if (selected == "Poziom paliwa [%]")
            {
                historyChart.Series["Poziom paliwa"].Enabled = true;
                area.AxisY.Title = "Poziom paliwa [%]";
                area.AxisY.TitleForeColor = Color.Gold;
            }
            else
            {
                historyChart.Series["Temperatura skrzyni"].Enabled = true;
                area.AxisY.Title = "Temperatura skrzyni [°C]";
                area.AxisY.TitleForeColor = Color.MediumOrchid;
            }
            area.AxisY.LineColor = area.AxisY.TitleForeColor;
            historyChart.Invalidate();
        }

        private void ExportCsv()
        {
            if (!File.Exists(csvPath))
            {
                statusLabel.Text = "Brak pliku historii do eksportu.";
                return;
            }

            using (var dialog = new SaveFileDialog
            {
                Title = "Eksport historii Magnum Monitor",
                Filter = "Pliki CSV (*.csv)|*.csv|Wszystkie pliki (*.*)|*.*",
                DefaultExt = "csv",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = "MagnumMonitorTelemetry.csv"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;

                try
                {
                    string sourcePath = Path.GetFullPath(csvPath);
                    string targetPath = Path.GetFullPath(dialog.FileName);
                    if (string.Equals(sourcePath, targetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        statusLabel.Text = "To jest bieżący plik historii; wybierz inną nazwę kopii.";
                        return;
                    }

                    long copiedBytes = 0;
                    using (var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var target = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        // Export a consistent snapshot of the bytes present when export starts.
                        long remaining = source.Length;
                        byte[] buffer = new byte[81920];
                        while (remaining > 0)
                        {
                            int requested = (int)Math.Min(buffer.Length, remaining);
                            int read = source.Read(buffer, 0, requested);
                            if (read <= 0)
                                break;

                            target.Write(buffer, 0, read);
                            copiedBytes += read;
                            remaining -= read;
                        }

                        target.Flush();
                    }

                    statusLabel.Text = "Eksport CSV zakończony: " +
                        copiedBytes.ToString("N0", CultureInfo.CurrentCulture) + " bajtów.";
                }
                catch (Exception ex)
                {
                    statusLabel.Text = "Nie można wyeksportować CSV: " + ex.Message;
                }
            }
        }

        private void RefreshHistory()
        {
            try
            {
                if (!File.Exists(csvPath))
                {
                    statusLabel.Text = "Brak pliku historii. Wykres pojawi się po otrzymaniu pierwszych danych.";
                    ResetHistory();
                    ClearSeries();
                    return;
                }

                using (var stream = new FileStream(csvPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long fileLength = stream.Length;
                    if (!historyInitialized || fileLength < lastReadPosition)
                        InitializeReadPosition(stream, fileLength);
                    else
                        stream.Position = lastReadPosition;

                    // Snapshot the available length. If the monitor appends while this
                    // pass is running, the next timer tick will pick up the new bytes.
                    long availableLength = stream.Length;
                    ReadCompleteLines(stream, availableLength);
                }

                ReplacePoints("Temperatura silnika", temperatures);
                ReplacePoints("Obroty silnika", rpms);
                ReplacePoints("Napięcie instalacji", voltages);
                ReplacePoints("Poziom paliwa", fuels);
                ReplacePoints("Temperatura skrzyni", transmissionTemperatures);

                statusLabel.Text = "Próbki w pamięci (maks. 500 na parametr): temp. silnika " +
                    temperatures.Count.ToString(CultureInfo.InvariantCulture) + ", obroty " +
                    rpms.Count.ToString(CultureInfo.InvariantCulture) + ", napięcie " +
                    voltages.Count.ToString(CultureInfo.InvariantCulture) + ", paliwo " +
                    fuels.Count.ToString(CultureInfo.InvariantCulture) + ", skrzynia " +
                    transmissionTemperatures.Count.ToString(CultureInfo.InvariantCulture) +
                    ". Odczyt przyrostowy co 5 sekund.";
            }
            catch (Exception ex)
            {
                statusLabel.Text = "Nie można odczytać historii: " + ex.Message;
            }
        }

        private void InitializeReadPosition(FileStream stream, long fileLength)
        {
            ResetHistory();

            long startPosition = Math.Max(0, fileLength - MaximumInitialHistoryBytes);
            if (startPosition == 0)
            {
                stream.Position = 0;
                lastReadPosition = 0;
            }
            else
            {
                // Start after the first LF found in the partial first line. This avoids
                // trying to parse a CSV row cut in half by the bounded initial window.
                stream.Position = startPosition;
                while (stream.Position < fileLength)
                {
                    int value = stream.ReadByte();
                    if (value == '\n')
                        break;
                }
                lastReadPosition = stream.Position;
            }

            historyInitialized = true;
        }

        private void ReadCompleteLines(FileStream stream, long availableLength)
        {
            stream.Position = lastReadPosition;
            long lineStartPosition = stream.Position;
            using (var lineBuffer = new MemoryStream())
            {
                while (stream.Position < availableLength)
                {
                    int next = stream.ReadByte();
                    if (next < 0)
                        break;

                    if (next == '\n')
                    {
                        string line = Encoding.UTF8.GetString(lineBuffer.ToArray()).TrimEnd('\r');
                        lineBuffer.SetLength(0);

                        // The file header is skipped only when reading from byte zero.
                        if (lineStartPosition != 0)
                            ProcessCsvLine(line);

                        lineStartPosition = stream.Position;
                        lastReadPosition = stream.Position;
                    }
                    else
                    {
                        lineBuffer.WriteByte((byte)next);
                    }
                }

                // Keep the offset at the beginning of a partial row. It will be read
                // again when the next timer tick sees the completed LF-terminated row.
                lastReadPosition = lineBuffer.Length > 0 ? lineStartPosition : stream.Position;
            }
        }

        private void ProcessCsvLine(string line)
        {
            List<string> fields = ParseCsvLine(line);
            if (fields.Count < 7)
                return;

            DateTime timestamp;
            if (!DateTime.TryParse(fields[0], CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out timestamp))
                return;

            double value;
            if (TryValue(fields[2], -40, 200, out value))
                AddRecent(temperatures, timestamp, value);
            if (TryValue(fields[1], 0, 4000, out value))
                AddRecent(rpms, timestamp, value);
            if (TryValue(fields[3], 0, 40, out value))
                AddRecent(voltages, timestamp, value);
            if (TryValue(fields[4], 0, 100, out value))
                AddRecent(fuels, timestamp, value);
            if (TryValue(fields[6], -40, 200, out value))
                AddRecent(transmissionTemperatures, timestamp, value);
        }

        private static bool TryValue(string text, double minimum, double maximum, out double value)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                !double.IsNaN(value) && !double.IsInfinity(value) &&
                value >= minimum && value <= maximum;
        }

        private static void AddRecent(Queue<DataPoint> points, DateTime timestamp, double value)
        {
            points.Enqueue(new DataPoint(timestamp.ToOADate(), value));
            while (points.Count > MaximumPointsPerSeries)
                points.Dequeue();
        }

        private void ReplacePoints(string name, Queue<DataPoint> points)
        {
            Series series = historyChart.Series[name];
            series.Points.Clear();
            foreach (DataPoint point in points)
                series.Points.Add(point);
        }

        private void ResetHistory()
        {
            temperatures.Clear();
            rpms.Clear();
            voltages.Clear();
            fuels.Clear();
            transmissionTemperatures.Clear();
            lastReadPosition = 0;
            historyInitialized = false;
        }

        private void ClearSeries()
        {
            foreach (Series series in historyChart.Series)
                series.Points.Clear();
        }

        // CSV reader supporting quoted fields, escaped double quotes and empty fields.
        private static List<string> ParseCsvLine(string line)
        {
            var fields = new List<string>();
            var field = new StringBuilder();
            bool quoted = false;

            for (int i = 0; i < line.Length; i++)
            {
                char current = line[i];
                if (quoted)
                {
                    if (current == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            quoted = false;
                        }
                    }
                    else
                    {
                        field.Append(current);
                    }
                }
                else if (current == ',')
                {
                    fields.Add(field.ToString());
                    field.Clear();
                }
                else if (current == '"' && field.Length == 0)
                {
                    quoted = true;
                }
                else
                {
                    field.Append(current);
                }
            }

            fields.Add(field.ToString());
            return fields;
        }
    }
}
