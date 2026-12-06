using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace AgOpenGPS
{
    /// <summary>
    /// Read-only local preview of recorded spray GPS tracks.
    /// This is a track plot, not a Geoportal basemap or proof of sprayed coverage.
    /// </summary>
    internal sealed class AgroChemTrackViewerForm : Form
    {
        private readonly ListBox recordsList = new ListBox();
        private readonly Panel trackPanel = new Panel();
        private readonly Label details = new Label();
        private readonly IList<AgroChemRecord> records;

        public AgroChemTrackViewerForm()
        {
            Text = "AgroChem GPS – historia i ślad przejazdu";
            StartPosition = FormStartPosition.CenterParent;
            Width = 900;
            Height = 650;
            MinimumSize = new Size(640, 480);
            Font = new Font("Tahoma", 9F);
            records = AgroChemRecordStore.LoadAll().OrderByDescending(r => r.DateLocal).ToList();

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(10),
                ColumnCount = 2,
                RowCount = 2
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 290));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            recordsList.Dock = DockStyle.Fill;
            recordsList.IntegralHeight = false;
            recordsList.SelectedIndexChanged += (sender, args) => UpdateSelection();
            layout.Controls.Add(recordsList, 0, 0);

            trackPanel.Dock = DockStyle.Fill;
            trackPanel.BackColor = Color.White;
            trackPanel.BorderStyle = BorderStyle.FixedSingle;
            trackPanel.Paint += DrawTrack;
            layout.Controls.Add(trackPanel, 1, 0);

            details.Dock = DockStyle.Fill;
            details.AutoSize = true;
            details.Padding = new Padding(6);
            details.Text = "Wybierz zabieg z listy.";
            layout.Controls.Add(details, 0, 1);
            layout.SetColumnSpan(details, 2);

            foreach (AgroChemRecord record in records)
                recordsList.Items.Add(new RecordListItem(record));

            if (recordsList.Items.Count > 0) recordsList.SelectedIndex = 0;
            else details.Text = "Brak zapisanych zabiegów.";
        }

        private void UpdateSelection()
        {
            RecordListItem item = recordsList.SelectedItem as RecordListItem;
            if (item == null) return;
            AgroChemRecord record = item.Record;
            int count = record.GpsTrack == null ? 0 : record.GpsTrack.Count;
            int segments = record.GpsTrack == null ? 0 : record.GpsTrack.Count(p => p.StartsNewSegment);
            details.Text = string.Format(CultureInfo.CurrentCulture,
                "{0:yyyy-MM-dd HH:mm} | Pole: {1} | Uprawa: {2} | Preparat: {3}\r\n" +
                "Punkty śladu: {4} | Odcinki: {5} | Dystans: {6:N0} m | Powierzchnia: {7:N3} ha ({8})",
                record.DateLocal, record.FieldName, record.Crop, record.Product, count, segments,
                record.GpsTrackDistanceMetres, record.AreaHa,
                record.AreaMeasurementMethod == "GPS_TRACK_ESTIMATE" ? "szacunek GPS" : "wpis ręczny");
            trackPanel.Invalidate();
        }

        private void DrawTrack(object sender, PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Color.White);
            RecordListItem item = recordsList.SelectedItem as RecordListItem;
            List<AgroChemGpsPoint> points = item == null || item.Record.GpsTrack == null
                ? new List<AgroChemGpsPoint>()
                : item.Record.GpsTrack.Where(IsValid).ToList();

            if (points.Count < 2)
            {
                using (var brush = new SolidBrush(Color.DimGray))
                using (var font = new Font(Font.FontFamily, 11F))
                {
                    string message = points.Count == 0
                        ? "Ten zabieg nie ma zapisanego śladu GPS."
                        : "Za mało punktów do narysowania trasy.";
                    SizeF size = e.Graphics.MeasureString(message, font);
                    e.Graphics.DrawString(message, font, brush,
                        Math.Max(8, (trackPanel.Width - size.Width) / 2),
                        Math.Max(8, (trackPanel.Height - size.Height) / 2));
                }
                return;
            }

            const float margin = 35F;
            double referenceLatitude = points.Average(p => p.Latitude);
            double referenceLongitude = points.Average(p => p.Longitude);
            double cosLatitude = Math.Cos(referenceLatitude * Math.PI / 180.0);
            var projected = points.Select(p => new PointF(
                (float)((p.Longitude - referenceLongitude) * cosLatitude),
                (float)(p.Latitude - referenceLatitude))).ToList();

            float minX = projected.Min(p => p.X);
            float maxX = projected.Max(p => p.X);
            float minY = projected.Min(p => p.Y);
            float maxY = projected.Max(p => p.Y);
            float spanX = Math.Max(0.000001F, maxX - minX);
            float spanY = Math.Max(0.000001F, maxY - minY);
            float availableWidth = Math.Max(1F, trackPanel.ClientSize.Width - margin * 2);
            float availableHeight = Math.Max(1F, trackPanel.ClientSize.Height - margin * 2);
            float scale = Math.Min(availableWidth / spanX, availableHeight / spanY);
            float offsetX = (trackPanel.ClientSize.Width - spanX * scale) / 2F;
            float offsetY = (trackPanel.ClientSize.Height - spanY * scale) / 2F;

            Func<PointF, PointF> transform = p => new PointF(
                offsetX + (p.X - minX) * scale,
                trackPanel.ClientSize.Height - (offsetY + (p.Y - minY) * scale));

            using (var gridPen = new Pen(Color.Gainsboro, 1F))
            using (var routePen = new Pen(Color.RoyalBlue, 3F))
            using (var startBrush = new SolidBrush(Color.ForestGreen))
            using (var endBrush = new SolidBrush(Color.Firebrick))
            using (var textBrush = new SolidBrush(Color.Black))
            using (var font = new Font(Font.FontFamily, 9F))
            {
                for (int x = 20; x < trackPanel.ClientSize.Width; x += 50)
                    e.Graphics.DrawLine(gridPen, x, 0, x, trackPanel.ClientSize.Height);
                for (int y = 20; y < trackPanel.ClientSize.Height; y += 50)
                    e.Graphics.DrawLine(gridPen, 0, y, trackPanel.ClientSize.Width, y);

                var segment = new List<PointF>();
                for (int i = 0; i < points.Count; i++)
                {
                    PointF point = transform(projected[i]);
                    if (points[i].StartsNewSegment && segment.Count > 0)
                    {
                        if (segment.Count > 1) e.Graphics.DrawLines(routePen, segment.ToArray());
                        segment.Clear();
                    }
                    segment.Add(point);
                }
                if (segment.Count > 1) e.Graphics.DrawLines(routePen, segment.ToArray());

                PointF first = transform(projected[0]);
                PointF last = transform(projected[projected.Count - 1]);
                e.Graphics.FillEllipse(startBrush, first.X - 6, first.Y - 6, 12, 12);
                e.Graphics.FillEllipse(endBrush, last.X - 6, last.Y - 6, 12, 12);
                e.Graphics.DrawString("START", font, textBrush, first.X + 8, first.Y + 5);
                e.Graphics.DrawString("KONIEC", font, textBrush, last.X + 8, last.Y + 5);
                e.Graphics.DrawString("N ↑", font, textBrush, 8, 8);
            }
        }

        private static bool IsValid(AgroChemGpsPoint point)
        {
            return point != null &&
                !double.IsNaN(point.Latitude) && !double.IsInfinity(point.Latitude) &&
                !double.IsNaN(point.Longitude) && !double.IsInfinity(point.Longitude) &&
                point.Latitude >= -90 && point.Latitude <= 90 &&
                point.Longitude >= -180 && point.Longitude <= 180 &&
                (point.Latitude != 0 || point.Longitude != 0);
        }

        private sealed class RecordListItem
        {
            public AgroChemRecord Record { get; private set; }

            public RecordListItem(AgroChemRecord record) { Record = record; }

            public override string ToString()
            {
                return string.Format(CultureInfo.CurrentCulture, "{0:yyyy-MM-dd HH:mm} | {1} | {2}",
                    Record.DateLocal, Record.FieldName, Record.Product);
            }
        }
    }
}
