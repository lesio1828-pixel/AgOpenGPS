using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Text;
using System.Xml;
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
        private readonly ComboBox fieldFilter = new ComboBox();
        private readonly DateTimePicker dateFromFilter = new DateTimePicker();
        private readonly DateTimePicker dateToFilter = new DateTimePicker();
        private readonly TextBox searchFilter = new TextBox();
        private readonly Label resultCount = new Label();
        private readonly GMapControl mapControl = new GMapControl();
        private readonly GMapOverlay trackOverlay = new GMapOverlay("agrochem-spray-track");
        private readonly GMapOverlay boundaryOverlay = new GMapOverlay("agrochem-field-boundary");
        private readonly GMapOverlay overlapOverlay = new GMapOverlay("agrochem-potential-overlap");
        private readonly CheckBox showOverlapLayer = new CheckBox();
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

            var leftPanel = new Panel { Dock = DockStyle.Fill };
            var filterPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(2)
            };
            fieldFilter.DropDownStyle = ComboBoxStyle.DropDownList;
            fieldFilter.Width = 270;
            fieldFilter.Items.Add("(wszystkie pola)");
            foreach (string field in records.Select(r => r.FieldName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase))
                fieldFilter.Items.Add(field);
            fieldFilter.SelectedIndex = 0;
            fieldFilter.SelectedIndexChanged += (sender, args) => ApplyFilters();

            dateFromFilter.Width = 135;
            dateFromFilter.Format = DateTimePickerFormat.Custom;
            dateFromFilter.CustomFormat = "dd.MM.yyyy";
            dateFromFilter.ShowCheckBox = true;
            dateFromFilter.Checked = false;
            dateFromFilter.ValueChanged += (sender, args) => ApplyFilters();
            dateToFilter.Width = 135;
            dateToFilter.Format = DateTimePickerFormat.Custom;
            dateToFilter.CustomFormat = "dd.MM.yyyy";
            dateToFilter.ShowCheckBox = true;
            dateToFilter.Checked = false;
            dateToFilter.ValueChanged += (sender, args) => ApplyFilters();

            searchFilter.Width = 260;
            searchFilter.TextChanged += (sender, args) => ApplyFilters();

            filterPanel.Controls.Add(new Label { Text = "Szukaj (preparat/uprawa/agrofag):", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
            filterPanel.Controls.Add(searchFilter);
            filterPanel.Controls.Add(new Label { Text = "Pole:", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
            filterPanel.Controls.Add(fieldFilter);
            filterPanel.Controls.Add(new Label { Text = "Od:", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
            filterPanel.Controls.Add(dateFromFilter);
            filterPanel.Controls.Add(new Label { Text = "Do:", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
            filterPanel.Controls.Add(dateToFilter);
            var btnClearFilters = new Button { Text = "Wyczyść filtry", AutoSize = true, Height = 30 };
            btnClearFilters.Click += (sender, args) =>
            {
                fieldFilter.SelectedIndex = 0;
                dateFromFilter.Checked = false;
                dateToFilter.Checked = false;
                searchFilter.Clear();
                ApplyFilters();
            };
            filterPanel.Controls.Add(btnClearFilters);
            leftPanel.Controls.Add(recordsList);
            leftPanel.Controls.Add(filterPanel);

            recordsList.Dock = DockStyle.Fill;
            recordsList.IntegralHeight = false;
            recordsList.SelectedIndexChanged += (sender, args) => UpdateSelection();
            layout.Controls.Add(leftPanel, 0, 0);

            mapControl.Dock = DockStyle.Fill;
            mapControl.MinZoom = 5;
            mapControl.MaxZoom = 19;
            mapControl.Zoom = 17;
            mapControl.ShowCenter = false;
            mapControl.DragButton = MouseButtons.Left;
            mapControl.Overlays.Add(boundaryOverlay);
            mapControl.Overlays.Add(trackOverlay);
            mapControl.Overlays.Add(overlapOverlay);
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

            var footer = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true
            };
            details.AutoSize = true;
            details.Padding = new Padding(6);
            details.Text = "Wybierz zabieg z listy.";
            footer.Controls.Add(details);
            resultCount.AutoSize = true;
            resultCount.Padding = new Padding(6);
            footer.Controls.Add(resultCount);
            showOverlapLayer.Text = "Pokaż możliwe nakładki";
            showOverlapLayer.AutoSize = true;
            showOverlapLayer.Checked = true;
            showOverlapLayer.Padding = new Padding(6);
            showOverlapLayer.CheckedChanged += (sender, args) =>
            {
                overlapOverlay.IsVisibile = showOverlapLayer.Checked;
                mapControl.Refresh();
            };
            footer.Controls.Add(showOverlapLayer);
            var overlapLegend = new Label
            {
                AutoSize = true,
                Text = "Legenda: niebieski — ślad GPS; pomarańczowy — potencjalne nakładanie",
                ForeColor = Color.DarkSlateGray,
                Padding = new Padding(6)
            };
            footer.Controls.Add(overlapLegend);
            var btnExportGpx = new Button { Text = "Eksportuj ślad GPX", AutoSize = true, Height = 36 };
            btnExportGpx.Click += (sender, args) => ExportSelectedTrackAsGpx();
            footer.Controls.Add(btnExportGpx);
            layout.Controls.Add(footer, 0, 1);
            layout.SetColumnSpan(footer, 2);

            ApplyFilters();
            if (recordsList.Items.Count == 0) details.Text = "Brak zapisanych zabiegów.";
        }

        private void ApplyFilters()
        {
            string selectedField = fieldFilter.SelectedItem as string;
            bool filterByField = !string.IsNullOrWhiteSpace(selectedField) &&
                !string.Equals(selectedField, "(wszystkie pola)", StringComparison.Ordinal);

            DateTime? from = dateFromFilter.Checked ? dateFromFilter.Value.Date : (DateTime?)null;
            DateTime? to = dateToFilter.Checked ? dateToFilter.Value.Date : (DateTime?)null;
            if (from.HasValue && to.HasValue && from.Value > to.Value)
            {
                recordsList.BeginUpdate();
                recordsList.Items.Clear();
                recordsList.EndUpdate();
                resultCount.Text = "Wyniki: 0";
                trackOverlay.Routes.Clear();
                boundaryOverlay.Polygons.Clear();
                overlapOverlay.Routes.Clear();
                mapControl.Refresh();
                details.Text = "Nieprawidłowy zakres dat: data „Od” jest późniejsza niż data „Do”.";
                return;
            }

            string search = (searchFilter.Text ?? "").Trim();
            RecordListItem previous = recordsList.SelectedItem as RecordListItem;
            recordsList.BeginUpdate();
            recordsList.Items.Clear();
            foreach (AgroChemRecord record in records)
            {
                if (filterByField && !string.Equals(record.FieldName, selectedField,
                    StringComparison.OrdinalIgnoreCase)) continue;
                if (search.Length > 0 &&
                    !ContainsText(record.Product, search) &&
                    !ContainsText(record.Crop, search) &&
                    !ContainsText(record.Target, search)) continue;
                if (from.HasValue && record.DateLocal.Date < from.Value) continue;
                if (to.HasValue && record.DateLocal.Date > to.Value) continue;
                recordsList.Items.Add(new RecordListItem(record));
            }
            recordsList.EndUpdate();
            resultCount.Text = "Wyniki: " + recordsList.Items.Count.ToString(CultureInfo.CurrentCulture);

            if (previous != null)
            {
                for (int i = 0; i < recordsList.Items.Count; i++)
                {
                    RecordListItem item = recordsList.Items[i] as RecordListItem;
                    if (item != null && ReferenceEquals(item.Record, previous.Record))
                    {
                        recordsList.SelectedIndex = i;
                        return;
                    }
                }
            }

            if (recordsList.Items.Count > 0) recordsList.SelectedIndex = 0;
            else
            {
                trackOverlay.Routes.Clear();
                boundaryOverlay.Polygons.Clear();
                overlapOverlay.Routes.Clear();
                mapControl.Refresh();
                details.Text = "Brak zabiegów dla wybranych filtrów.";
            }
        }

        private static bool ContainsText(string value, string search)
        {
            return !string.IsNullOrEmpty(value) &&
                value.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private void ExportSelectedTrackAsGpx()
        {
            RecordListItem item = recordsList.SelectedItem as RecordListItem;
            if (item == null || item.Record.GpsTrack == null)
            {
                MessageBox.Show(this, "Wybrany zabieg nie zawiera śladu GPS.", "Eksport GPX",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<AgroChemGpsPoint> points = item.Record.GpsTrack.Where(IsValid).ToList();
            if (points.Count == 0)
            {
                MessageBox.Show(this, "Brak poprawnych punktów GPS do eksportu.", "Eksport GPX",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string safeField = string.Join("_", (item.Record.FieldName ?? "pole").Split(Path.GetInvalidFileNameChars()));
            string defaultName = string.Format(CultureInfo.InvariantCulture, "AgroChem_{0:yyyyMMdd_HHmm}_{1}.gpx",
                item.Record.DateLocal, string.IsNullOrWhiteSpace(safeField) ? "pole" : safeField);
            using (var dialog = new SaveFileDialog
            {
                Title = "Zapisz ślad GPS w formacie GPX",
                Filter = "Plik GPX (*.gpx)|*.gpx",
                DefaultExt = "gpx",
                AddExtension = true,
                FileName = defaultName
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    WriteGpx(dialog.FileName, item.Record, points);
                    MessageBox.Show(this, "Wyeksportowano ślad GPS. Plik zawiera trasę przejazdu, nie potwierdzenie opryskania.",
                        "Eksport GPX", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się wyeksportować GPX: " + ex.Message,
                        "Eksport GPX", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static void WriteGpx(string fileName, AgroChemRecord record, IList<AgroChemGpsPoint> points)
        {
            var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true };
            const string gpxNamespace = "http://www.topografix.com/GPX/1/1";
            using (XmlWriter writer = XmlWriter.Create(fileName, settings))
            {
                writer.WriteStartDocument();
                writer.WriteStartElement("gpx", gpxNamespace);
                writer.WriteAttributeString("version", "1.1");
                writer.WriteAttributeString("creator", "AgroChem GPS / AgOpenGPS");
                writer.WriteStartElement("metadata", gpxNamespace);
                writer.WriteElementString("name", gpxNamespace, string.Format(CultureInfo.InvariantCulture,
                    "AgroChem GPS - {0}", record.FieldName ?? "pole"));
                writer.WriteElementString("desc", gpxNamespace, "Ślad przejazdu GPS. Nie jest dowodem faktycznego opryskania.");
                writer.WriteEndElement();
                writer.WriteStartElement("trk", gpxNamespace);
                writer.WriteElementString("name", gpxNamespace, string.Format(CultureInfo.InvariantCulture,
                    "{0:yyyy-MM-dd HH:mm} - {1}", record.DateLocal, record.Product ?? "zabieg"));

                bool segmentOpen = false;
                foreach (AgroChemGpsPoint point in points)
                {
                    if (!segmentOpen || point.StartsNewSegment)
                    {
                        if (segmentOpen) writer.WriteEndElement();
                        writer.WriteStartElement("trkseg", gpxNamespace);
                        segmentOpen = true;
                    }

                    writer.WriteStartElement("trkpt", gpxNamespace);
                    writer.WriteAttributeString("lat", point.Latitude.ToString("R", CultureInfo.InvariantCulture));
                    writer.WriteAttributeString("lon", point.Longitude.ToString("R", CultureInfo.InvariantCulture));
                    writer.WriteElementString("time", gpxNamespace, point.TimestampLocal.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
                    writer.WriteEndElement();
                }
                if (segmentOpen) writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
        }

        private void UpdateSelection()
        {
            RecordListItem item = recordsList.SelectedItem as RecordListItem;
            if (item == null) return;
            AgroChemRecord record = item.Record;
            int count = record.GpsTrack == null ? 0 : record.GpsTrack.Count;
            int segments = record.GpsTrack == null ? 0 : record.GpsTrack.Count(p => p.StartsNewSegment);
            details.Text = string.Format(CultureInfo.CurrentCulture,
                "{0:yyyy-MM-dd HH:mm} | Pole: {1} | Uprawa: {2} | Preparat: {3} | Cel: {4}\r\n" +
                "BBCH: {5} | Dawka: {6:N3} {7} | Łącznie preparatu: {8:N3} {9} | Woda: {10:N0} l/ha ({11:N0} l łącznie)\r\n" +
                "Powierzchnia: {12:N3} ha ({13}) | Punkty śladu: {14} | Odcinki: {15} | Dystans: {16:N0} m\r\n" +
                "Kontrola etykiety: {17} | Planowany zbiór: {18}",
                record.DateLocal, record.FieldName, record.Crop, record.Product, record.Target,
                record.Bbch.HasValue ? record.Bbch.Value.ToString(CultureInfo.InvariantCulture) : "nie podano",
                record.DosePerHa, record.DoseUnit, record.TotalProduct, record.DoseUnit == "l/ha" ? "l" :
                    (record.DoseUnit == "kg/ha" ? "kg" : (record.DoseUnit == "ml/ha" ? "ml" : "g")),
                record.WaterPerHa, record.TotalWaterLitres, record.AreaHa,
                record.AreaMeasurementMethod == "GPS_TRACK_ESTIMATE" ? "szacunek GPS — bez korekty nakładek" : "wpis ręczny",
                count, segments, record.GpsTrackDistanceMetres,
                string.IsNullOrWhiteSpace(record.LabelVerification) ? "NIEPOTWIERDZONA" : record.LabelVerification,
                record.PlannedHarvestDate.HasValue ? record.PlannedHarvestDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "nie podano");
            DrawSelectedTrack();
        }

        private void DrawSelectedTrack()
        {
            trackOverlay.Routes.Clear();
            boundaryOverlay.Polygons.Clear();
            overlapOverlay.Routes.Clear();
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

            if (item.Record.GpsTrack != null && item.Record.GpsTrack.Count >= 2 &&
                item.Record.EffectiveSprayWidthMetres > 0 &&
                item.Record.AreaMeasurementMethod == "GPS_TRACK_ESTIMATE")
            {
                try
                {
                    AgroChemGpsOverlapAnalyzer.Result overlap = AgroChemGpsOverlapAnalyzer.Analyze(
                        item.Record.GpsTrack, (double)item.Record.EffectiveSprayWidthMetres);
                    foreach (AgroChemGpsOverlapAnalyzer.PotentialOverlapSegment fragment in overlap.PotentialSegments)
                    {
                        var highlighted = new List<PointLatLng>
                        {
                            new PointLatLng(fragment.StartLatitude, fragment.StartLongitude),
                            new PointLatLng(fragment.EndLatitude, fragment.EndLongitude)
                        };
                        overlapOverlay.Routes.Add(new GMapRoute(highlighted, "Możliwa nakładka")
                        {
                            Stroke = new Pen(Color.OrangeRed, 7F)
                        });
                    }

                    details.Text += overlap.HasPotentialOverlap
                        ? "\r\nPOMARAŃCZOWY: możliwe nakładki (" +
                            overlap.PotentialOverlapPairs.ToString(CultureInfo.CurrentCulture) +
                            " par; maks. szacowana szerokość " +
                            overlap.MaximumPotentialOverlapWidthMetres.ToString("N1", CultureInfo.CurrentCulture) +
                            " m). To wskazanie diagnostyczne, nie potwierdzenie oprysku."
                        : "\r\nNie wykryto długich, równoległych nakładek.";
                }
                catch (Exception ex)
                {
                    details.Text += "\r\nAnaliza nakładek niedostępna: " + ex.Message;
                }
            }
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
                return string.Format(CultureInfo.CurrentCulture, "{0:yyyy-MM-dd HH:mm} | {1} | {2} | {3}",
                    Record.DateLocal, Record.FieldName, Record.Crop, Record.Product);
            }
        }
    }
}
