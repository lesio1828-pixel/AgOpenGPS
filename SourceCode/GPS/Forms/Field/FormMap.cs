using AgLibrary.Logging;
using AgOpenGPS.Core;
using AgOpenGPS.Core.Models;
using AgOpenGPS.Core.Streamers;
using AgOpenGPS.Core.Translations;
using AgOpenGPS.Forms;
using AgOpenGPS.Helpers;
using GMap.NET;
using GMap.NET.MapProviders;
using GMap.NET.WindowsForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AgOpenGPS
{
    public partial class FormMap : Form
    {
        //access to the main GPS form and all its variables
        private readonly FormGPS mf = null;

        private bool isClosing;
        private GMapPolygon polygon;
        private GMapOverlay overlay = new GMapOverlay();
        private Point lastMouseLocation;
        private bool isColorMap = true;
        private readonly List<List<PointLatLng>> geoportalPreviewRings = new List<List<PointLatLng>>();
        private readonly List<GMapPolygon> geoportalPreviewPolygons = new List<GMapPolygon>();
        private readonly List<string> geoportalSelectedParcelWkts = new List<string>();
        private TextBox txtGeoportalParcel;
        private Button btnGeoportalGps;
        private Button btnGeoportalSearch;
        private Button btnGeoportalAccept;
        private CheckBox chkGeoportalOrtho;
        private CheckBox chkGeoportalMapPick;
        private FlowLayoutPanel geoportalPanel;

        public FormMap(Form callingForm)
        {
            //get copy of the calling main form
            mf = callingForm as FormGPS;

            InitializeComponent();
            //translate all the controls
            this.Text = gStr.gsMapForBackground;
            labelNewBoundary.Text = gStr.gsNewFromDefault + " " + gStr.gsBoundary;
            labelBoundary.Text = gStr.gsBoundary;
            lblPoints.Text = gStr.gsPoints + ":";
            labelBackground.Text = gStr.gsBackground;

            gMapControl.MapProvider = GMapProviders.BingHybridMap;
            gMapControl.ShowCenter = false;
            gMapControl.DragButton = MouseButtons.Left;

            polygon = new GMapPolygon(new List<PointLatLng>(), "bingLine")
            {
                Fill = Brushes.Transparent,
                Stroke = new Pen(Color.White, 4f) { LineJoin = LineJoin.Round }
            };
            overlay.Polygons.Add(polygon);
            gMapControl.Overlays.Add(overlay);
            AddGeoportalControls();
            gMapControl.SizeChanged += (s, e) => ResizeGeoportalPanel();
        }


        private void AddGeoportalControls()
        {
            geoportalPanel = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = true,
                MaximumSize = new Size(Math.Max(240, gMapControl.ClientSize.Width - 16), 0),
                BackColor = Color.FromArgb(225, 248, 250, 249),
                Padding = new Padding(7),
                Margin = new Padding(8),
                Location = new Point(8, 8),
                Anchor = AnchorStyles.Top | AnchorStyles.Left,
                Name = "geoportalPanel"
            };

            txtGeoportalParcel = new TextBox
            {
                Width = 150,
                Font = new Font("Tahoma", 9.5f),
                AccessibleName = "Nazwa miejscowości",
                PlaceholderText = "Wpisz miejscowość"
            };
            btnGeoportalSearch = new GeoportalButton { Text = "Szukaj miejscowości", Size = new Size(170, 36) };
            btnGeoportalGps = new GeoportalButton { Text = "Działka pod GPS", Size = new Size(145, 36) };
            btnGeoportalAccept = new GeoportalButton { Text = "Zatwierdź granicę", Size = new Size(150, 36), Enabled = false };
            chkGeoportalOrtho = new GeoportalToggle { Text = "Ortofoto GUGiK", Size = new Size(132, 36) };
            chkGeoportalMapPick = new GeoportalToggle
            {
                Text = "Wybierz z mapy",
                Size = new Size(145, 36)
            };

            // Keep Geoportal controls visually consistent with AgOpenGPS' flat Tahoma controls.
            StyleGeoportalTextBox(txtGeoportalParcel);
            StyleGeoportalButton(btnGeoportalSearch);
            StyleGeoportalButton(btnGeoportalGps);
            StyleGeoportalButton(btnGeoportalAccept);
            StyleGeoportalToggle(chkGeoportalOrtho);
            StyleGeoportalToggle(chkGeoportalMapPick);

            chkGeoportalOrtho.CheckedChanged += (s, e) =>
            {
                if (!chkGeoportalOrtho.Checked)
                {
                    gMapControl.MapProvider = GMapProviders.BingHybridMap;
                    return;
                }

                try
                {
                    GeoportalOrthoProvider.Register();
                    gMapControl.MapProvider = GeoportalOrthoProvider.Instance;
                }
                catch (Exception ex)
                {
                    chkGeoportalOrtho.Checked = false;
                    MessageBox.Show(this, "Nie udało się uruchomić ortofotomapy GUGiK. " + ex.Message,
                        "Geoportal", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            txtGeoportalParcel.Enter += (s, e) => ShowTouchKeyboard();
            btnGeoportalSearch.Click += async (s, e) => await SearchGeoportalByLocalityAsync();
            btnGeoportalGps.Click += async (s, e) => await SearchGeoportalByGpsAsync();
            btnGeoportalAccept.Click += (s, e) => AcceptGeoportalBoundary();
            chkGeoportalMapPick.CheckedChanged += (s, e) =>
            {
                gMapControl.Cursor = chkGeoportalMapPick.Checked ? Cursors.Hand : Cursors.Cross;
                if (chkGeoportalMapPick.Checked)
                    Text = "Geoportal: kliknij działkę na mapie";
                else
                    UpdateWindowTitle();
            };

            geoportalPanel.Controls.Add(txtGeoportalParcel);
            geoportalPanel.Controls.Add(btnGeoportalSearch);
            geoportalPanel.Controls.Add(btnGeoportalGps);
            geoportalPanel.Controls.Add(btnGeoportalAccept);
            geoportalPanel.Controls.Add(chkGeoportalOrtho);
            geoportalPanel.Controls.Add(chkGeoportalMapPick);
            // The orthophoto remains the full map background; Geoportal controls
            // are layered directly over the map surface.
            gMapControl.Controls.Add(geoportalPanel);
            ResizeGeoportalPanel();
            geoportalPanel.BringToFront();
        }

        private void ResizeGeoportalPanel()
        {
            if (geoportalPanel == null || gMapControl == null) return;
            geoportalPanel.MaximumSize = new Size(Math.Max(240, gMapControl.ClientSize.Width - 16), 0);
            geoportalPanel.PerformLayout();
        }

        private void ShowTouchKeyboard()
        {
            try
            {
                if (Process.GetProcessesByName("TabTip").Length > 0) return;
                string tabTip = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
                    "Microsoft Shared", "Ink", "TabTip.exe");
                if (File.Exists(tabTip))
                {
                    Process.Start(new ProcessStartInfo { FileName = tabTip, UseShellExecute = true });
                    return;
                }
            }
            catch (Exception) { }

            try
            {
                if (Process.GetProcessesByName("osk").Length == 0)
                    Process.Start(new ProcessStartInfo { FileName = "osk.exe", UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie można uruchomić klawiatury ekranowej Windows: " + ex.Message,
                    "Geoportal", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static void StyleGeoportalButton(Button button)
        {
            button.AutoSize = false;
            button.Margin = new Padding(4);
            button.Padding = new Padding(8, 3, 8, 3);
            button.Font = new Font("Tahoma", 9F, FontStyle.Bold, GraphicsUnit.Point);
            button.ForeColor = Color.FromArgb(42, 55, 50);
            button.BackColor = Color.White;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.UseVisualStyleBackColor = false;
            button.Cursor = Cursors.Hand;
        }

        private static void StyleGeoportalToggle(CheckBox toggle)
        {
            toggle.AutoSize = false;
            toggle.Margin = new Padding(4);
            toggle.Padding = new Padding(7, 3, 7, 3);
            toggle.Font = new Font("Tahoma", 9F, FontStyle.Bold, GraphicsUnit.Point);
            toggle.ForeColor = Color.FromArgb(42, 55, 50);
            toggle.BackColor = Color.White;
            toggle.Appearance = Appearance.Button;
            toggle.FlatStyle = FlatStyle.Flat;
            toggle.FlatAppearance.BorderSize = 0;
            toggle.UseVisualStyleBackColor = false;
            toggle.Cursor = Cursors.Hand;
        }

        private static void StyleGeoportalTextBox(TextBox textBox)
        {
            textBox.Width = 150;
            textBox.Height = 28;
            textBox.Margin = new Padding(3);
            textBox.BorderStyle = BorderStyle.FixedSingle;
            textBox.Font = new Font("Tahoma", 9F, FontStyle.Regular, GraphicsUnit.Point);
        }

        private sealed class GeoportalButton : Button
        {
            public GeoportalButton()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle bounds = ClientRectangle;
                bounds.Width -= 1;
                bounds.Height -= 1;
                bool hovered = bounds.Contains(PointToClient(Cursor.Position));
                bool pressed = Capture && hovered;
                Color fill = !Enabled ? Color.FromArgb(235, 237, 236) :
                    pressed ? Color.FromArgb(174, 218, 202) :
                    hovered ? Color.FromArgb(225, 239, 232) : Color.White;
                Color foreground = Enabled ? Color.FromArgb(42, 55, 50) : Color.Gray;

                using (GraphicsPath path = RoundedRectangle(bounds, 9))
                using (SolidBrush brush = new SolidBrush(fill))
                using (Pen border = new Pen(Color.FromArgb(177, 194, 185), 1))
                {
                    e.Graphics.FillPath(brush, path);
                    e.Graphics.DrawPath(border, path);
                }

                TextRenderer.DrawText(e.Graphics, Text, Font, bounds, foreground,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Invalidate(); }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Invalidate(); }
        }

        private sealed class GeoportalToggle : CheckBox
        {
            public GeoportalToggle()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle bounds = ClientRectangle;
                bounds.Width -= 1;
                bounds.Height -= 1;
                bool hovered = bounds.Contains(PointToClient(Cursor.Position));
                Color fill = Checked ? Color.FromArgb(190, 226, 211) :
                    hovered ? Color.FromArgb(225, 239, 232) : Color.White;
                Color borderColor = Checked ? Color.FromArgb(75, 145, 116) : Color.FromArgb(177, 194, 185);

                using (GraphicsPath path = RoundedRectangle(bounds, 9))
                using (SolidBrush brush = new SolidBrush(fill))
                using (Pen border = new Pen(borderColor, Checked ? 2 : 1))
                {
                    e.Graphics.FillPath(brush, path);
                    e.Graphics.DrawPath(border, path);
                }

                TextRenderer.DrawText(e.Graphics, Text, Font, bounds,
                    Color.FromArgb(42, 55, 50),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }

            private void OnCheckedChangedInvalidate(object sender, EventArgs e) { Invalidate(); }
        }

        private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
        {
            int diameter = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        private async Task SearchGeoportalByGpsAsync()
        {
            try
            {
                btnGeoportalGps.Enabled = false;
                var position = mf.AppModel.CurrentLatLon;
                var parcel = await GeoportalClient.FindParcelByPositionAsync(position.Latitude, position.Longitude);
                ShowGeoportalParcel(parcel);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie udało się znaleźć działki pod pozycją GPS. " + ex.Message,
                    "Geoportal", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                btnGeoportalGps.Enabled = true;
            }
        }

        private async Task SearchGeoportalByMapPointAsync(PointLatLng point)
        {
            try
            {
                if (btnGeoportalGps != null) btnGeoportalGps.Enabled = false;
                if (btnGeoportalSearch != null) btnGeoportalSearch.Enabled = false;
                if (btnGeoportalAccept != null) btnGeoportalAccept.Enabled = false;

                var parcel = await GeoportalClient.FindParcelByPositionAsync(point.Lat, point.Lng);
                ShowGeoportalParcel(parcel, true);
                Text = "Geoportal: " +
                    (string.IsNullOrWhiteSpace(parcel.ParcelId) ? parcel.ParcelNumber : parcel.ParcelId);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie udało się znaleźć działki w miejscu kliknięcia. " + ex.Message,
                    "Geoportal", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                if (btnGeoportalGps != null) btnGeoportalGps.Enabled = true;
                if (btnGeoportalSearch != null) btnGeoportalSearch.Enabled = true;
            }
        }

        private async Task SearchGeoportalByLocalityAsync()
        {
            try
            {
                btnGeoportalSearch.Enabled = false;
                var locality = await GeoportalClient.FindLocationByNameAsync(txtGeoportalParcel.Text);
                ClearGeoportalPreview();
                gMapControl.Position = new PointLatLng(locality.Latitude, locality.Longitude);
                gMapControl.Zoom = locality.Zoom;
                Text = "Geoportal: " + locality.DisplayName;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie udało się znaleźć miejscowości. " + ex.Message,
                    "Geoportal", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                btnGeoportalSearch.Enabled = true;
            }
        }

        private void ShowGeoportalParcel(GeoportalClient.ParcelResult parcel, bool append = false)
        {
            if (!append) ClearGeoportalPreview();
            if (geoportalSelectedParcelWkts.Contains(parcel.Wkt, StringComparer.Ordinal))
            {
                Text = "Geoportal: ta działka jest już zaznaczona";
                return;
            }
            geoportalPreviewRings.AddRange(GeoportalClient.ParseOuterRings(parcel.Wkt));
            geoportalPreviewRings.RemoveAll(ring => ring == null || ring.Count < 3);
            if (geoportalPreviewRings.Count == 0)
            {
                MessageBox.Show(this, "Geoportal nie zwrócił poprawnej geometrii granicy działki.",
                    "Geoportal", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            geoportalSelectedParcelWkts.Add(parcel.Wkt);
            int index = geoportalPreviewPolygons.Count;
            foreach (var ring in GeoportalClient.ParseOuterRings(parcel.Wkt))
            {
                var preview = new GMapPolygon(ring, "geoportalPreview" + index++)
                {
                    Fill = new SolidBrush(Color.FromArgb(35, Color.Orange)),
                    Stroke = new Pen(Color.OrangeRed, 3f) { LineJoin = LineJoin.Round }
                };
                geoportalPreviewPolygons.Add(preview);
                overlay.Polygons.Add(preview);
                gMapControl.UpdatePolygonLocalPosition(preview);
            }

            var first = geoportalPreviewRings[0][0];
            gMapControl.Position = first;
            btnGeoportalAccept.Enabled = geoportalPreviewRings.Count > 0;
            Text = "Geoportal: " + (string.IsNullOrWhiteSpace(parcel.ParcelId) ? parcel.ParcelNumber : parcel.ParcelId);
        }

        private void ClearGeoportalPreview()
        {
            foreach (var preview in geoportalPreviewPolygons)
            {
                overlay.Polygons.Remove(preview);
                preview.Stroke?.Dispose();
                preview.Fill?.Dispose();
            }
            geoportalPreviewPolygons.Clear();
            geoportalPreviewRings.Clear();
            geoportalSelectedParcelWkts.Clear();
            btnGeoportalAccept.Enabled = false;
        }

        private void AcceptGeoportalBoundary()
        {
            if (geoportalPreviewRings.Count == 0) return;

            // Boundary index zero is the outer field boundary. Never append an imported parcel
            // to an existing list, where AgOpenGPS would interpret it as an inner boundary.
            if (mf.bnd.bndList.Count > 0)
            {
                MessageBox.Show(this,
                    "To pole ma już zdefiniowaną granicę. Import Geoportalu nie zmieni istniejących granic. " +
                    "Otwórz nowe pole albo usuń obecną granicę przed importem.",
                    "Geoportal", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<PointLatLng> mergedRing;
            try
            {
                mergedRing = GeoportalClient.MergeAdjacentParcels(geoportalSelectedParcelWkts);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie można połączyć zaznaczonych działek w jedno pole. " + ex.Message,
                    "Geoportal", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var boundary = new CBoundaryList();
            foreach (var point in mergedRing)
            {
                GeoCoord geoCoord = mf.AppModel.LocalPlane.ConvertWgs84ToGeoCoord(
                    new Wgs84(point.Lat, point.Lng));
                boundary.fenceLine.Add(new vec3(geoCoord));
            }

            boundary.CalculateFenceArea(0);
            boundary.FixFenceLine(0);
            mf.bnd.bndList.Add(boundary);

            mf.fd.UpdateFieldBoundaryGUIAreas();
            mf.CalculateMinMax();
            mf.FileSaveBoundary();
            mf.bnd.BuildTurnLines();
            mf.btnABDraw.Visible = true;

            ClearGeoportalPreview();
            ResetPolygonAndMarkers();
            FormDialog.Show(gStr.gsBoundary, "Granica działki z Geoportalu została dodana do pola.", DialogSeverity.Info);
        }

        private void FormMap_Load(object sender, EventArgs e)
        {
            Size = Properties.Settings.Default.setWindow_BingMapSize;

            gMapControl.Zoom = Properties.Settings.Default.setWindow_BingZoom;
            gMapControl.Position = new PointLatLng(
                mf.AppModel.CurrentLatLon.Latitude,
                mf.AppModel.CurrentLatLon.Longitude);

            cboxDrawMap.Checked = mf.worldGrid.HasBingMap;

            if (mf.worldGrid.HasBingMap) cboxDrawMap.Image = Properties.Resources.MappingOn;
            else cboxDrawMap.Image = Properties.Resources.MappingOff;

            if (!ScreenHelper.IsOnScreen(Bounds))
            {
                Top = 0;
                Left = 0;
            }

            btnDeleteAll.Enabled = true;
        }

        private void FormMap_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (!isClosing)
            {
                e.Cancel = true;
                return;
            }
            Properties.Settings.Default.setWindow_BingMapSize = Size;
            Properties.Settings.Default.setWindow_BingZoom = (int)gMapControl.Zoom;
            Properties.Settings.Default.Save();
        }

        public void CloseFromOwner()
        {
            isClosing = true;
            Close();
        }

        private void btnExit_Click(object sender, EventArgs e)
        {
            CloseFromOwner();
        }

        private void UpdateWindowTitle()
        {
            PointLatLng pos = gMapControl.FromLocalToLatLng(lastMouseLocation.X, lastMouseLocation.Y);
            Text = $"Mouse = {PointLatLngToString(pos)} / Zoom = {gMapControl.Zoom} ";
        }

        private void gMapControl_MouseMove(object sender, MouseEventArgs e)
        {
            lastMouseLocation = e.Location;
            UpdateWindowTitle();
        }

        private void gMapControl_MouseWheel(object sender, MouseEventArgs e)
        {
            UpdateWindowTitle();
        }

        private void btnGo_Click(object sender, EventArgs e)
        {
            gMapControl.Position = new PointLatLng(
                mf.AppModel.CurrentLatLon.Latitude,
                mf.AppModel.CurrentLatLon.Longitude);
            if (polygon.Points.Count == 0)
            {
                overlay.Markers.Clear();

                // Create marker's location point
                var point = new PointLatLng(
                    mf.AppModel.CurrentLatLon.Latitude,
                    mf.AppModel.CurrentLatLon.Longitude);

                // Create marker instance: specify location on the map and radius
                var marker = new GMapMarkerCircle(point, 5f);

                // Add marker to the map
                overlay.Markers.Add(marker);
            }
            UpdateWindowTitle();
        }

        private async void gMapControl_OnMapClick(PointLatLng pointClick, MouseEventArgs e)
        {
            if (chkGeoportalMapPick != null && chkGeoportalMapPick.Checked)
            {
                await SearchGeoportalByMapPointAsync(pointClick);
                return;
            }

            if (!cboxEnableLineDraw.Checked)
                return;

            if (polygon.Points.Count == 0)
                overlay.Markers.Clear();

            polygon.Points.Add(pointClick);
            gMapControl.UpdatePolygonLocalPosition(polygon);

            // Create marker instance: specify location on the map, radius and label
            var marker = new GMapMarkerCircle(pointClick, 4f, polygon.Points.Count.ToString());

            // Add marker to the map
            overlay.Markers.Add(marker);
        }

        private void btnDeletePoint_Click(object sender, EventArgs e)
        {
            if (polygon.Points.Count == 0)
                return;

            string sNum = polygon.Points.Count.ToString();

            polygon.Points.RemoveAt(polygon.Points.Count - 1);
            gMapControl.UpdatePolygonLocalPosition(polygon);

            foreach (var marker in overlay.Markers.OfType<GMapMarkerCircle>())
            {
                if (marker.Label == sNum)
                {
                    overlay.Markers.Remove(marker);
                    break;
                }
            }
        }

        private void btnAddFence_Click(object sender, EventArgs e)
        {
            if (polygon.Points.Count > 2)
            {
                CBoundaryList New = new CBoundaryList();
                foreach (var point in polygon.Points)
                {
                    GeoCoord geoCoord = mf.AppModel.LocalPlane.ConvertWgs84ToGeoCoord(new Wgs84(point.Lat, point.Lng));
                    New.fenceLine.Add(new vec3(geoCoord));
                }

                New.CalculateFenceArea(mf.bnd.bndList.Count);
                New.FixFenceLine(mf.bnd.bndList.Count);

                mf.bnd.bndList.Add(New);
                mf.fd.UpdateFieldBoundaryGUIAreas();

                //turn lines made from boundaries
                mf.CalculateMinMax();
                mf.FileSaveBoundary();
                mf.bnd.BuildTurnLines();
                mf.btnABDraw.Visible = true;
            }

            cboxEnableLineDraw.Checked = false;

            //clean up line
            ResetPolygonAndMarkers();

            btnAddFence.Enabled = false;
            btnDeletePoint.Enabled = false;
        }

        private void btnDeleteAll_Click(object sender, EventArgs e)
        {
            if (polygon.Points.Count > 0)
            {
                ResetPolygonAndMarkers();
                return;
            }

            if (mf.bnd.bndList == null || mf.bnd.bndList.Count == 0)
            {
                FormDialog.Show(gStr.gsBoundary, gStr.gsNoBoundary, DialogSeverity.Error);
                return;
            }

            DialogResult result = FormDialog.ShowQuestion(
                gStr.gsDeleteForSure,
                "Delete Last Field Boundary Made?");


            if (result == DialogResult.OK)
            {
                int cnt = mf.bnd.bndList.Count;
                mf.bnd.bndList[cnt - 1].hdLine?.Clear();
                mf.bnd.bndList.RemoveAt(cnt - 1);

                mf.FileSaveBoundary();
                mf.bnd.BuildTurnLines();
                mf.fd.UpdateFieldBoundaryGUIAreas();
                mf.btnABDraw.Visible = false;
            }

            cboxEnableLineDraw.Checked = false;

            //clean up line
            ResetPolygonAndMarkers();

            btnAddFence.Enabled = false;
            btnDeletePoint.Enabled = false;
        }

        private void cboxEnableLineDraw_Click(object sender, EventArgs e)
        {
            if (cboxEnableLineDraw.Checked)
            {
                FormDialog.Show("Boundary Create Mode", "Touch Map to Create The Boundary", DialogSeverity.Info);
                btnAddFence.Enabled = true;
                btnDeletePoint.Enabled = true;
                Log.EventWriter("Bing Touch Boundary started");
            }
            else
            {
                btnAddFence.Enabled = false;
                btnDeletePoint.Enabled = false;
            }

            ResetPolygonAndMarkers();
        }

        private GeoCoord GeoCoordFormMapPoint(PointLatLng mapPoint)
        {
            return mf.AppModel.LocalPlane.ConvertWgs84ToGeoCoord(new Wgs84(mapPoint.Lat, mapPoint.Lng));
        }

        // Returns null if bingMap is too big
        private BingMap CreateBingMap()
        {
            BingMap bingMap = null;
            PointLatLng topLeft = gMapControl.ViewArea.LocationTopLeft;
            PointLatLng bottomRight = gMapControl.ViewArea.LocationRightBottom;
            GeoBoundingBox geoBoundingBox = GeoBoundingBox.CreateEmpty();

            geoBoundingBox.Include(GeoCoordFormMapPoint(topLeft));
            geoBoundingBox.Include(GeoCoordFormMapPoint(bottomRight));

            bool tooBig =
                4000 < Math.Abs(geoBoundingBox.MaxNorthing) ||
                4000 < Math.Abs(geoBoundingBox.MinEasting) ||
                4000 < Math.Abs(geoBoundingBox.MinNorthing) ||
                4000 < Math.Abs(geoBoundingBox.MaxEasting);
            if (!tooBig)
            {
                Bitmap bitmap = new Bitmap(gMapControl.Width, gMapControl.Height);
                // The Geoportal toolbar is a child control layered over the map.
                // Do not bake its buttons into the OpenGL background texture.
                bool toolbarVisible = geoportalPanel != null && geoportalPanel.Visible;
                try
                {
                    if (toolbarVisible) geoportalPanel.Visible = false;
                    gMapControl.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                }
                finally
                {
                    if (toolbarVisible) geoportalPanel.Visible = true;
                }

                if (!isColorMap)
                {
                    bitmap = glm.MakeGrayscale3(bitmap);
                }

                // Add the source credit after optional grayscale conversion so
                // the attribution remains crisp and readable on the saved texture.
                if (chkGeoportalOrtho != null && chkGeoportalOrtho.Checked)
                    DrawGeoportalAttribution(bitmap);

                bingMap = new BingMap(geoBoundingBox, bitmap);
            }
            return bingMap;
        }

        private static void DrawGeoportalAttribution(Bitmap bitmap)
        {
            if (bitmap == null || bitmap.Width < 80 || bitmap.Height < 20) return;

            const string attribution = "Źródło: GUGiK / geoportal.gov.pl";
            using (Graphics graphics = Graphics.FromImage(bitmap))
            using (Font font = new Font("Tahoma", 8f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush textBrush = new SolidBrush(Color.FromArgb(245, 35, 45, 50)))
            using (SolidBrush backgroundBrush = new SolidBrush(Color.FromArgb(205, 255, 255, 255)))
            {
                SizeF measured = graphics.MeasureString(attribution, font);
                float x = Math.Max(2f, bitmap.Width - measured.Width - 12f);
                float y = Math.Max(2f, bitmap.Height - measured.Height - 8f);
                RectangleF background = new RectangleF(x - 4f, y - 2f,
                    measured.Width + 8f, measured.Height + 4f);
                graphics.FillRectangle(backgroundBrush, background);
                graphics.DrawString(attribution, font, textBrush, x, y);
            }
        }

        private void SetAndSaveBingMap(BingMap bingMap)
        {
            mf.worldGrid.BingMap = bingMap;

            BingMapStreamer streamer = new BingMapStreamer();
            streamer.TryWrite(bingMap, mf.AppCore.ActiveField.FieldDirectory);
        }

        private void cboxDrawMap_Click(object sender, EventArgs e)
        {
            if (polygon.Points.Count > 0)
            {
                FormDialog.Show(gStr.gsBoundary, "Finish Making Boundary", DialogSeverity.Info);
                cboxDrawMap.Checked = !cboxDrawMap.Checked;
                return;
            }

            if (cboxDrawMap.Checked)
            {
                cboxDrawMap.Image = Properties.Resources.MappingOn;
                BingMap bingMap = CreateBingMap();
                if (bingMap == null)
                {
                    // Keep the previously loaded background map intact when the
                    // selected Geoportal/Bing view cannot be captured.
                    cboxDrawMap.Checked = false;
                    cboxDrawMap.Image = Properties.Resources.MappingOff;
                    FormDialog.Show("Mapa tła", "Nie udało się zapisać widocznego obszaru mapy. Poprzednie tło pozostaje bez zmian.", DialogSeverity.Error);
                    Log.EventWriter("Background map capture failed; previous map retained");
                    return;
                }
                SetAndSaveBingMap(bingMap);
            }
            else
            {
                cboxDrawMap.Image = Properties.Resources.MappingOff;
                ResetMapGrid();
            }
        }

        private void ResetMapGrid()
        {
            SetAndSaveBingMap(null);
            ResetPolygonAndMarkers();
        }

        private void ResetPolygonAndMarkers()
        {
            polygon.Points.Clear();
            gMapControl.UpdatePolygonLocalPosition(polygon);
            overlay.Markers.Clear();
        }

        private void btnZoomOut_Click(object sender, EventArgs e)
        {
            int zoom = (int)gMapControl.Zoom;
            zoom--;
            if (zoom < 12) zoom = 12;
            gMapControl.Zoom = zoom;//mapControl
            UpdateWindowTitle();
        }

        private void btnZoomIn_Click(object sender, EventArgs e)
        {
            int zoom = (int)gMapControl.Zoom;
            zoom++;
            if (zoom > 19) zoom = 19;
            gMapControl.Zoom = zoom;//mapControl
            UpdateWindowTitle();
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            lblPoints.Text = (polygon.Points.Count > 0) ?
                (gStr.gsPoints + ": " + polygon.Points.Count.ToString()) :
                "";

            if (mf.bnd.bndList.Count == 0)
            {
                lblBnds.Text = gStr.gsNone;
            }
            else
            {
                lblBnds.Text = "1 " + gStr.gsOuter + "\r\n";
                if (1 < mf.bnd.bndList.Count)
                {
                    lblBnds.Text += (mf.bnd.bndList.Count - 1).ToString() + " " + gStr.gsInner;
                }
            }
        }

        private static string PointLatLngToString(PointLatLng point)
        {
            return point.Lat.ToString("N7") + ", " + point.Lng.ToString("N7");
        }

        private class GMapMarkerCircle : GMapMarker
        {
            private readonly float _radius;
            private readonly Brush _brush = Brushes.Red;
            private readonly Font _font = SystemFonts.DefaultFont;
            private readonly Brush _labelBrush = Brushes.Black;

            public GMapMarkerCircle(PointLatLng pos, float radius, string label = null)
                : base(pos)
            {
                _radius = radius;
                Label = label;
            }

            public string Label { get; }

            public override void OnRender(Graphics g)
            {
                g.FillEllipse(_brush, LocalPosition.X - _radius, LocalPosition.Y - _radius, 2 * _radius, 2 * _radius);

                if (Label != null)
                {
                    g.DrawString(Label, _font, _labelBrush, LocalPosition.X + _radius * 0.7f, LocalPosition.Y + _radius * 0.7f);
                }
            }
        }
    }
}