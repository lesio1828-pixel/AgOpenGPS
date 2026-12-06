using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using GMap.NET;
using GMap.NET.MapProviders;
using GMap.NET.WindowsForms;
using AgOpenGPS.Core.Models;

namespace AgOpenGPS
{
    /// <summary>
    /// Read-only local preview of recorded spray GPS tracks.
    /// This is a track plot, not a Geoportal basemap or proof of sprayed coverage.
    /// </summary>
    internal sealed class AgroChemTrackViewerForm : Form
    {
        private readonly ListBox recordsList = new ListBox();
        private readonly GMapControl mapControl = new GMapControl();
        private readonly GMapOverlay trackOverlay = new GMapOverlay("agrochem-spray-track");
        private readonly GMapOverlay boundaryOverlay = new GMapOverlay("agrochem-field-boundary");
        private readonly FormGPS gps;
        private readonly Label details = new Label();
        private readonly IList<AgroChemRecord> records;

        public AgroChemTrackViewerForm(FormGPS owner)
        {
            gps = owner ?? throw new ArgumentNullException(nameof(owner));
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

            mapControl.Dock = DockStyle.Fill;
            mapControl.MinZoom = 5;
            mapControl.MaxZoom = 19;
            mapControl.Zoom = 17;
            mapControl.ShowCenter = false;
            mapControl.DragButton = MouseButtons.Left;
            mapControl.Overlays.Add(boundaryOverlay);
            mapControl.Overlays.Add(trackOverlay);
            layout.Controls.Add(mapControl, 1, 0);
            try
            {
                GeoportalOrthoProvider.Register();
                mapControl.MapProvider = GeoportalOrthoProvider.Instance;
            }
            catch (Exception ex)
            {
                details.Text = "Nie można uruchomić ortofotomapy Geoportalu: " + ex.Message;
            }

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
            DrawSelectedTrack();
        }

        private void DrawSelectedTrack()
        {
            trackOverlay.Routes.Clear();
            boundaryOverlay.Polygons.Clear();
            RecordListItem item = recordsList.SelectedItem as RecordListItem;
            List<AgroChemGpsPoint> points = item == null || item.Record.GpsTrack == null
                ? new List<AgroChemGpsPoint>()
                : item.Record.GpsTrack.Where(IsValid).ToList();
            var mapPoints = new List<PointLatLng>();
            bool hasBoundary = DrawActiveFieldBoundary(mapPoints);

            if (points.Count == 0)
            {
                details.Text += "\r\nBrak poprawnych punktów GPS do wyświetlenia.";
                details.Text += hasBoundary
                    ? " Pokazano obrys aktywnego pola AgOpenGPS."
                    : " Brak również obrysu aktywnego pola.";
                FitMap(mapPoints);
                return;
            }

            var segment = new List<PointLatLng>();
            int routeNumber = 0;
            foreach (AgroChemGpsPoint point in points)
            {
                if (point.StartsNewSegment && segment.Count > 0)
                {
                    AddRouteSegment(segment, ++routeNumber);
                    segment = new List<PointLatLng>();
                }
                var location = new PointLatLng(point.Latitude, point.Longitude);
                segment.Add(location);
                mapPoints.Add(location);
            }
            if (segment.Count > 0) AddRouteSegment(segment, ++routeNumber);
            details.Text += hasBoundary
                ? "\r\nObrys: aktywna granica pola AgOpenGPS (nie granica ewidencyjna działki)."
                : "\r\nObrys aktywnego pola niedostępny lub nieprawidłowy.";
            FitMap(mapPoints);
        }

        private bool DrawActiveFieldBoundary(List<PointLatLng> mapPoints)
        {
            RecordListItem selected = recordsList.SelectedItem as RecordListItem;
            if (selected == null ||
                !string.Equals(selected.Record.FieldName == null ? "" : selected.Record.FieldName.Trim(),
                    gps.displayFieldName == null ? "" : gps.displayFieldName.Trim(),
                    StringComparison.OrdinalIgnoreCase))
                return false;

            if (gps.bnd == null || gps.bnd.bndList == null || gps.bnd.bndList.Count == 0 ||
                gps.AppModel.LocalPlane == null)
                return false;

            bool added = false;
            for (int i = 0; i < gps.bnd.bndList.Count; i++)
            {
                CBoundaryList boundary = gps.bnd.bndList[i];
                if (boundary == null || boundary.fenceLine == null || boundary.fenceLine.Count < 3)
                    continue;

                var polygonPoints = new List<PointLatLng>();
                foreach (vec3 vertex in boundary.fenceLine)
                {
                    Wgs84 coordinate = gps.AppModel.LocalPlane.ConvertGeoCoordToWgs84(
                        new GeoCoord(vertex.northing, vertex.easting));
                    if (!coordinate.IsValid) continue;
                    var point = new PointLatLng(coordinate.Latitude, coordinate.Longitude);
                    polygonPoints.Add(point);
                    mapPoints.Add(point);
                }

                if (polygonPoints.Count < 3) continue;
                string name = i == 0 ? "Obrys zewnętrzny pola AgOpenGPS" : "Wewnętrzny obrys pola AgOpenGPS " + i;
                var polygon = new GMapPolygon(polygonPoints, name)
                {
                    Stroke = new Pen(i == 0 ? Color.LimeGreen : Color.Orange, i == 0 ? 3F : 2F),
                    Fill = new SolidBrush(Color.FromArgb(i == 0 ? 18 : 12, i == 0 ? Color.LimeGreen : Color.Orange))
                };
                boundaryOverlay.Polygons.Add(polygon);
                added = true;
            }
            return added;
        }

        private void FitMap(List<PointLatLng> points)
        {
            if (points == null || points.Count == 0) return;
            double minLat = points.Min(p => p.Lat);
            double maxLat = points.Max(p => p.Lat);
            double minLng = points.Min(p => p.Lng);
            double maxLng = points.Max(p => p.Lng);
            mapControl.Position = new PointLatLng((minLat + maxLat) / 2.0, (minLng + maxLng) / 2.0);
            double span = Math.Max(Math.Max(0.00005, maxLat - minLat), Math.Max(0.00005, maxLng - minLng));
            mapControl.Zoom = Math.Max(mapControl.MinZoom, Math.Min(mapControl.MaxZoom,
                Math.Floor(Math.Log(360.0 / span, 2.0)) - 1));
            mapControl.Refresh();
        }

        private void AddRouteSegment(List<PointLatLng> points, int number)
        {
            if (points.Count < 2) return;
            var route = new GMapRoute(points, "Odcinek oprysku " + number)
            {
                Stroke = new Pen(Color.DodgerBlue, 4F)
            };
            trackOverlay.Routes.Add(route);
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
