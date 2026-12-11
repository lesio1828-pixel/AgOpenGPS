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
    /// Shows engine coolant temperature and RPM from the monitor CSV history.
    /// The CSV is opened with read/write sharing because the monitor appends to it live.
    /// </summary>
    internal sealed class FormMagnumHistoryChart : Form
    {
        private readonly string csvPath;
        private readonly Chart historyChart;
        private readonly Label statusLabel;
        private readonly System.Windows.Forms.Timer refreshTimer;

        public FormMagnumHistoryChart(string historyPath)
        {
            csvPath = historyPath;
            Text = "Magnum Monitor - temperatura i obroty silnika";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(900, 500);
            MinimumSize = new Size(620, 360);

            historyChart = new Chart { Dock = DockStyle.Fill, BackColor = Color.FromArgb(25, 29, 34) };
            var area = new ChartArea("History") { BackColor = Color.FromArgb(25, 29, 34) };
            area.AxisX.LabelStyle.ForeColor = Color.Gainsboro;
            area.AxisX.LabelStyle.Format = "HH:mm:ss";
            area.AxisX.LineColor = Color.Silver;
            area.AxisX.MajorGrid.LineColor = Color.FromArgb(65, 70, 76);
            area.AxisY.LabelStyle.ForeColor = Color.Gainsboro;
            area.AxisY.Title = "Temperatura [°C]";
            area.AxisY.TitleForeColor = Color.Orange;
            area.AxisY.LineColor = Color.Orange;
            area.AxisY.MajorGrid.LineColor = Color.FromArgb(65, 70, 76);
            area.AxisY.IsStartedFromZero = false;
            area.AxisY2.Enabled = AxisEnabled.True;
            area.AxisY2.LabelStyle.ForeColor = Color.DeepSkyBlue;
            area.AxisY2.Title = "Obroty [rpm]";
            area.AxisY2.TitleForeColor = Color.DeepSkyBlue;
            area.AxisY2.LineColor = Color.DeepSkyBlue;
            area.AxisY2.MajorGrid.Enabled = false;
            area.AxisY2.IsStartedFromZero = true;
            historyChart.ChartAreas.Add(area);

            historyChart.Series.Add(new Series("Temperatura silnika")
            {
                ChartType = SeriesChartType.Line,
                ChartArea = "History",
                XValueType = ChartValueType.DateTime,
                YValueType = ChartValueType.Double,
                BorderWidth = 2,
                Color = Color.Orange,
                YAxisType = AxisType.Primary
            });
            historyChart.Series.Add(new Series("Obroty silnika")
            {
                ChartType = SeriesChartType.Line,
                ChartArea = "History",
                XValueType = ChartValueType.DateTime,
                YValueType = ChartValueType.Double,
                BorderWidth = 2,
                Color = Color.DeepSkyBlue,
                YAxisType = AxisType.Secondary
            });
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

            refreshTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            refreshTimer.Tick += (sender, args) => RefreshHistory();
            FormClosed += (sender, args) => refreshTimer.Stop();
            RefreshHistory();
            refreshTimer.Start();
        }

        private void RefreshHistory()
        {
            var temperatures = new Queue<DataPoint>();
            var rpms = new Queue<DataPoint>();
            try
            {
                if (!File.Exists(csvPath))
                {
                    statusLabel.Text = "Brak pliku historii. Wykres pojawi się po otrzymaniu pierwszych danych.";
                    ClearSeries();
                    return;
                }

                using (var stream = new FileStream(csvPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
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

                        List<string> fields = ParseCsvLine(line);
                        if (fields.Count < 3)
                            continue;

                        DateTime timestamp;
                        if (!DateTime.TryParse(fields[0], CultureInfo.InvariantCulture,
                                DateTimeStyles.RoundtripKind, out timestamp))
                            continue;

                        double value;
                        if (double.TryParse(fields[2], NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                            IsFinite(value) && value >= -40 && value <= 200)
                            AddRecent(temperatures, new DataPoint(timestamp.ToOADate(), value));

                        if (fields.Count > 1 &&
                            double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                            IsFinite(value) && value >= 0 && value <= 4000)
                            AddRecent(rpms, new DataPoint(timestamp.ToOADate(), value));
                    }
                }

                ReplacePoints(historyChart.Series["Temperatura silnika"], temperatures);
                ReplacePoints(historyChart.Series["Obroty silnika"], rpms);
                statusLabel.Text = "Temperatura: " + temperatures.Count.ToString(CultureInfo.InvariantCulture) +
                    " próbek; obroty: " + rpms.Count.ToString(CultureInfo.InvariantCulture) +
                    " próbek. Odświeżanie co 5 sekund. Ostatnie maks. 500 próbek każdej serii.";
            }
            catch (Exception ex)
            {
                statusLabel.Text = "Nie można odczytać historii: " + ex.Message;
            }
        }

        private void ClearSeries()
        {
            foreach (Series series in historyChart.Series)
                series.Points.Clear();
        }

        private static void AddRecent(Queue<DataPoint> points, DataPoint point)
        {
            points.Enqueue(point);
            while (points.Count > 500)
                points.Dequeue();
        }

        private static void ReplacePoints(Series series, Queue<DataPoint> points)
        {
            series.Points.Clear();
            foreach (DataPoint point in points)
                series.Points.Add(point);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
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
                else if (current == ',' )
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
