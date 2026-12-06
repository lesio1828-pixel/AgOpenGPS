using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using GMap.NET;
using GMap.NET.MapProviders;
using GMap.NET.Projections;
using GMap.NET.WindowsForms;

namespace GeoportalTest
{
    internal sealed class GeoportalTestForm : Form
    {
        private const double HalfWorld = 20037508.342789244;
        private const string WmsEndpoint = "https://mapy.geoportal.gov.pl/wss/service/PZGIK/ORTO/WMS/StandardResolution";
        private readonly GMapControl map;
        private readonly TextBox latitude;
        private readonly TextBox longitude;
        private readonly NumericUpDown zoom;
        private readonly Label status;
        private readonly TextBox details;
        private readonly Button testButton;
        private static readonly HttpClient Http = new HttpClient();

        public GeoportalTestForm()
        {
            Text = "Geoportal WMS - test ortofotomapy";
            Width = 1100;
            Height = 760;
            MinimumSize = new Size(760, 520);
            StartPosition = FormStartPosition.CenterScreen;

            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 104,
                Padding = new Padding(8),
                WrapContents = true,
                AutoScroll = true
            };

            toolbar.Controls.Add(MakeLabel("Szerokość geogr.:"));
            latitude = MakeTextBox("52.2297", 92);
            toolbar.Controls.Add(latitude);
            toolbar.Controls.Add(MakeLabel("Długość geogr.:"));
            longitude = MakeTextBox("21.0122", 92);
            toolbar.Controls.Add(longitude);
            toolbar.Controls.Add(MakeLabel("Zoom:"));
            zoom = new NumericUpDown { Minimum = 2, Maximum = 23, Value = 17, Width = 58, Font = new Font("Segoe UI", 11f) };
            toolbar.Controls.Add(zoom);

            var goButton = new Button { Text = "Przejdź", AutoSize = true, Height = 36, Font = new Font("Segoe UI", 10f) };
            goButton.Click += (s, e) => SetMapPosition();
            toolbar.Controls.Add(goButton);

            testButton = new Button { Text = "TESTUJ WMS", AutoSize = true, Height = 36, Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
            testButton.Click += async (s, e) => await TestCurrentTile();
            toolbar.Controls.Add(testButton);

            var reloadButton = new Button { Text = "Odśwież mapę", AutoSize = true, Height = 36, Font = new Font("Segoe UI", 10f) };
            reloadButton.Click += (s, e) => map.ReloadMap();
            toolbar.Controls.Add(reloadButton);

            status = new Label
            {
                Text = "Gotowy. Przesuń mapę lub wybierz współrzędne i uruchom test WMS.",
                AutoSize = true,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Padding = new Padding(5, 10, 5, 5)
            };
            toolbar.Controls.Add(status);

            map = new GMapControl
            {
                Dock = DockStyle.Fill,
                MapProvider = GeoportalWmsProvider.Instance,
                MinZoom = 2,
                MaxZoom = 23,
                Zoom = 17,
                Position = new PointLatLng(52.2297, 21.0122),
                ShowCenter = false,
                DragButton = MouseButtons.Left,
                CanDragMap = true,
                MouseWheelZoomType = MouseWheelZoomType.MousePositionAndCenter
            };

            details = new TextBox
            {
                Dock = DockStyle.Bottom,
                Height = 70,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9f)
            };

            Controls.Add(map);
            Controls.Add(details);
            Controls.Add(toolbar);
            Shown += (s, e) => RegisterProvider();
        }

        private static Label MakeLabel(string value)
        {
            return new Label { Text = value, AutoSize = true, Padding = new Padding(4, 10, 0, 0), Font = new Font("Segoe UI", 10f) };
        }

        private static TextBox MakeTextBox(string value, int width)
        {
            return new TextBox { Text = value, Width = width, Font = new Font("Segoe UI", 11f) };
        }

        private void RegisterProvider()
        {
            try
            {
                GeoportalWmsProvider.Register();
                map.MapProvider = GeoportalWmsProvider.Instance;
                map.ReloadMap();
                status.Text = "Provider WMS ustawiony. Oczekiwanie na kafle Geoportalu.";
            }
            catch (Exception ex)
            {
                status.Text = "Błąd rejestracji providera: " + ex.Message;
            }
        }

        private void SetMapPosition()
        {
            double lat, lon;
            if (!double.TryParse(latitude.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out lat) ||
                !double.TryParse(longitude.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out lon) ||
                lat < -85.05112878 || lat > 85.05112878 || lon < -180 || lon > 180)
            {
                status.Text = "Nieprawidłowe współrzędne. Wpisz szerokość i długość geograficzną.";
                return;
            }

            map.Position = new PointLatLng(lat, lon);
            map.Zoom = (double)zoom.Value;
            map.ReloadMap();
            status.Text = "Ustawiono pozycję mapy.";
        }

        private async Task TestCurrentTile()
        {
            testButton.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try
            {
                PointLatLng center = map.Position;
                int z = (int)map.Zoom;
                long n = 1L << z;
                double latRad = center.Lat * Math.PI / 180.0;
                long tileX = (long)Math.Floor((center.Lng + 180.0) / 360.0 * n);
                long tileY = (long)Math.Floor((1.0 - Math.Log(Math.Tan(latRad) + 1.0 / Math.Cos(latRad)) / Math.PI) / 2.0 * n);
                tileX = Math.Max(0, Math.Min(n - 1, tileX));
                tileY = Math.Max(0, Math.Min(n - 1, tileY));

                double span = (HalfWorld * 2.0) / n;
                double minX = -HalfWorld + tileX * span;
                double maxX = minX + span;
                double maxY = HalfWorld - tileY * span;
                double minY = maxY - span;

                string url = string.Format(CultureInfo.InvariantCulture,
                    WmsEndpoint + "?SERVICE=WMS&VERSION=1.3.0&REQUEST=GetMap" +
                    "&LAYERS=Raster&STYLES=default&FORMAT=image/jpeg" +
                    "&CRS=EPSG:3857&BBOX={0},{1},{2},{3}&WIDTH=256&HEIGHT=256",
                    minX, minY, maxX, maxY);

                details.Text = "GET " + url + Environment.NewLine + "Oczekiwanie na odpowiedź serwera...";
                status.Text = "Testowanie kafla WMS...";
                HttpResponseMessage response = await Http.GetAsync(url);
                byte[] bytes = await response.Content.ReadAsByteArrayAsync();
                string contentType = response.Content.Headers.ContentType == null
                    ? "(brak)" : response.Content.Headers.ContentType.MediaType;

                if (!response.IsSuccessStatusCode)
                {
                    status.Text = "BŁĄD HTTP " + (int)response.StatusCode + " " + response.ReasonPhrase;
                    details.AppendText(Environment.NewLine + "Content-Type: " + contentType +
                        Environment.NewLine + "Odpowiedź: " + SafeText(bytes));
                    return;
                }

                using (var stream = new MemoryStream(bytes))
                using (var image = Image.FromStream(stream))
                {
                    status.Text = "OK - Geoportal zwrócił prawidłowy obraz " + image.Width + "x" + image.Height + ".";
                    details.AppendText(Environment.NewLine + "HTTP: " + (int)response.StatusCode +
                        Environment.NewLine + "Content-Type: " + contentType +
                        Environment.NewLine + "Rozmiar: " + bytes.Length + " B" +
                        Environment.NewLine + "Kafel XYZ: z=" + z + ", x=" + tileX + ", y=" + tileY +
                        Environment.NewLine + "Obraz: " + image.Width + "x" + image.Height);
                }
            }
            catch (Exception ex)
            {
                status.Text = "TEST NIEUDANY: " + ex.Message;
                details.AppendText(Environment.NewLine + ex);
            }
            finally
            {
                Cursor = Cursors.Default;
                testButton.Enabled = true;
            }
        }

        private static string SafeText(byte[] bytes)
        {
            string value = System.Text.Encoding.UTF8.GetString(bytes);
            if (value.Length > 1200) value = value.Substring(0, 1200);
            return value;
        }
    }

    internal sealed class GeoportalWmsProvider : GMapProvider
    {
        private static readonly Guid ProviderId = new Guid("9C7D94F0-61B7-4C6C-A2B2-74DAD4D12001");
        public static readonly GeoportalWmsProvider Instance = new GeoportalWmsProvider();
        private const string Endpoint = "https://mapy.geoportal.gov.pl/wss/service/PZGIK/ORTO/WMS/StandardResolution";
        private const double HalfWorld = 20037508.342789244;
        private GMapProvider[] overlays;

        private GeoportalWmsProvider() { MaxZoom = 23; }

        public override Guid Id { get { return ProviderId; } }
        public override string Name { get { return "GUGiK Ortofotomapa WMS TEST"; } }
        public override PureProjection Projection { get { return MercatorProjection.Instance; } }
        public override GMapProvider[] Overlays
        {
            get
            {
                if (overlays == null) overlays = new GMapProvider[] { this };
                return overlays;
            }
        }

        public static void Register()
        {
            FieldInfo field = typeof(GMapProviders).GetField("DbHash", BindingFlags.Static | BindingFlags.NonPublic);
            var providers = field == null ? null : field.GetValue(null) as Dictionary<int, GMapProvider>;
            if (providers == null) throw new InvalidOperationException("Nie znaleziono rejestru providerów GMap.NET.");
            if (!providers.ContainsKey(Instance.DbId)) providers.Add(Instance.DbId, Instance);
        }

        public override PureImage GetTileImage(GPoint pos, int zoom)
        {
            if (zoom < 0 || zoom > MaxZoom) return null;
            long count = 1L << zoom;
            if (pos.X < 0 || pos.Y < 0 || pos.X >= count || pos.Y >= count) return null;

            double span = (HalfWorld * 2.0) / count;
            double minX = -HalfWorld + pos.X * span;
            double maxX = minX + span;
            double maxY = HalfWorld - pos.Y * span;
            double minY = maxY - span;
            string url = string.Format(CultureInfo.InvariantCulture,
                Endpoint + "?SERVICE=WMS&VERSION=1.3.0&REQUEST=GetMap" +
                "&LAYERS=Raster&STYLES=default&FORMAT=image/jpeg" +
                "&CRS=EPSG:3857&BBOX={0},{1},{2},{3}&WIDTH=256&HEIGHT=256",
                minX, minY, maxX, maxY);
            return GetTileImageUsingHttp(url);
        }
    }
}
