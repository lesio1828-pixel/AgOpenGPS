using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

namespace AgOpenGPS.Forms
{
    /// <summary>
    /// Displays recent engine coolant temperature samples from the monitor CSV history.
    /// The file is opened with read/write sharing because the monitor appends to it live.
    /// </summary>
    internal sealed class FormMagnumHistoryChart : Form
    {
        private readonly string csvPath;
        private readonly Chart temperatureChart;
        private readonly Label statusLabel;
        private readonly System.Windows.Forms.Timer refreshTimer;

        public FormMagnumHistoryChart(string historyPath)
        {
            csvPath = historyPath;
            Text = "Magnum Monitor - historia temperatury silnika";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(850, 480);
            MinimumSize = new Size(600, 350);

            temperatureChart = new Chart { Dock = DockStyle.Fill, BackColor = Color.FromArgb(25, 29, 34) };
            var area = new ChartArea("Temperature")
            {
                BackColor = Color.FromArgb(25, 29, 34)
            };
            area.AxisX.LabelStyle.ForeColor = Color.Gainsboro;
            area.AxisX.LabelStyle.Format = "HH:mm";
            area.AxisX.LineColor = Color.Silver;
            area.AxisX.MajorGrid.LineColor = Color.FromArgb(65, 70, 76);
            area.AxisY.LabelStyle.ForeColor = Color.Gainsboro;
            area.AxisY.Title = "Temperatura [°C]";
            area.AxisY.TitleForeColor = Color.Gainsboro;
            area.AxisY.LineColor = Color.Silver;
            area.AxisY.MajorGrid.LineColor = Color.FromArgb(65, 70, 76);
            area.AxisY.IsStartedFromZero = false;
            temperatureChart.ChartAreas.Add(area);

            var series = new Series("Temperatura silnika")
            {
                ChartType = SeriesChartType.Line,
                ChartArea = "Temperature",
                XValueType = ChartValueType.DateTime,
                YValueType = ChartValueType.Double,
                BorderWidth = 2,
                Color = Color.Orange
            };
            temperatureChart.Series.Add(series);
            temperatureChart.Legends.Add(new Legend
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
            Controls.Add(temperatureChart);
            Controls.Add(statusLabel);

            refreshTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            refreshTimer.Tick += (sender, args) => RefreshHistory();
            FormClosed += (sender, args) => refreshTimer.Stop();
            RefreshHistory();
            refreshTimer.Start();
        }

        private void RefreshHistory()
        {
            var recent = new Queue<DataPoint>();
            try
            {
                if (!File.Exists(csvPath))
                {
                    statusLabel.Text = "Brak pliku historii. Wykres pojawi się po otrzymaniu pierwszych danych.";
                    temperatureChart.Series[0].Points.Clear();
                    return;
                }

                using (var stream = new FileStream(csvPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream))
                {
                    string line;
                    bool headerSkipped = false;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (!headerSkipped)
                        {
                            headerSkipped = true;
                            continue;
                        }

                        string[] fields = line.Split(',');
                        if (fields.Length < 3)
                            continue;

                        DateTime timestamp;
                        double temperature;
                        string timestampText = Unquote(fields[0]);
                        string temperatureText = Unquote(fields[2]);
                        if (!DateTime.TryParse(timestampText, CultureInfo.InvariantCulture,
                                DateTimeStyles.RoundtripKind, out timestamp) ||
                            !double.TryParse(temperatureText, NumberStyles.Float,
                                CultureInfo.InvariantCulture, out temperature) ||
                            double.IsNaN(temperature) || double.IsInfinity(temperature))
                            continue;

                        recent.Enqueue(new DataPoint(timestamp.ToOADate(), temperature));
                        while (recent.Count > 500)
                            recent.Dequeue();
                    }
                }

                Series series = temperatureChart.Series[0];
                series.Points.Clear();
                foreach (DataPoint point in recent)
                    series.Points.Add(point);

                statusLabel.Text = recent.Count == 0
                    ? "Brak poprawnych odczytów temperatury w historii."
                    : "Ostatnie " + recent.Count.ToString(CultureInfo.InvariantCulture) +
                      " odczytów. Odświeżanie co 5 sekund. Źródło: " + Path.GetFileName(csvPath);
            }
            catch (Exception ex)
            {
                statusLabel.Text = "Nie można odczytać historii: " + ex.Message;
            }
        }

        private static string Unquote(string value)
        {
            value = value.Trim();
            if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
                return value.Substring(1, value.Length - 2).Replace("""", """);
            return value;
        }
    }
}
