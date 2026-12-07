using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;

namespace AgOpenGPS
{
    /// <summary>
    /// Minimal client for the official GUGiK ULDK parcel-location service.
    /// ULDK returns WKT in EPSG:4326 so it can be displayed by GMap.NET directly.
    /// </summary>
    internal static class GeoportalClient
    {
        private static readonly HttpClient Client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(25)
        };

        private const string Endpoint = "https://uldk.gugik.gov.pl/";

        public sealed class LocationResult
        {
            public double Latitude { get; set; }
            public double Longitude { get; set; }
            public int Zoom { get; set; }
            public string DisplayName { get; set; }
        }

        /// <summary>Finds a Polish locality by name and returns its map center.</summary>
        public static async Task<LocationResult> FindLocationByNameAsync(string locality)
        {
            if (string.IsNullOrWhiteSpace(locality))
                throw new ArgumentException("Wpisz nazwę miejscowości.", nameof(locality));

            if (Client.DefaultRequestHeaders.UserAgent.Count == 0)
                Client.DefaultRequestHeaders.UserAgent.ParseAdd("AgOpenGPS/6.9 (Geoportal locality search)");

            string url = "https://nominatim.openstreetmap.org/search?format=jsonv2&limit=1&country=Poland&q=" +
                         Uri.EscapeDataString(locality.Trim());
            using (var response = await Client.GetAsync(url).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(json) || json.Trim() == "[]")
                    throw new InvalidOperationException("Nie znaleziono miejscowości w Polsce. Sprawdź pisownię nazwy.");

                Match latMatch = Regex.Match(json, "\\\"lat\\\"\\s*:\\s*\\\"(?<value>[-+0-9.eE]+)\\\"");
                Match lonMatch = Regex.Match(json, "\\\"lon\\\"\\s*:\\s*\\\"(?<value>[-+0-9.eE]+)\\\"");
                Match nameMatch = Regex.Match(json, "\\\"display_name\\\"\\s*:\\s*\\\"(?<value>[^\\\"]*)\\\"");
                double latitude = 0, longitude = 0;
                if (!latMatch.Success || !lonMatch.Success ||
                    !double.TryParse(latMatch.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out latitude) ||
                    !double.TryParse(lonMatch.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out longitude))
                    throw new InvalidOperationException("Usługa wyszukiwania zwróciła nieprawidłowe współrzędne.");

                string displayName = nameMatch.Success
                    ? Regex.Unescape(nameMatch.Groups["value"].Value)
                    : locality.Trim();
                return new LocationResult
                {
                    Latitude = latitude,
                    Longitude = longitude,
                    Zoom = 13,
                    DisplayName = displayName
                };
            }
        }

        public sealed class ParcelResult
        {
            public string Wkt { get; set; }
            public string ParcelId { get; set; }
            public string ParcelNumber { get; set; }
        }

        public static Task<ParcelResult> FindParcelByPositionAsync(double latitude, double longitude)
        {
            if (latitude < -90 || latitude > 90) throw new ArgumentOutOfRangeException(nameof(latitude));
            if (longitude < -180 || longitude > 180) throw new ArgumentOutOfRangeException(nameof(longitude));

            // ULDK XY uses X,Y order. For EPSG:4326 this is longitude,latitude.
            string xy = longitude.ToString("R", CultureInfo.InvariantCulture) + "," +
                        latitude.ToString("R", CultureInfo.InvariantCulture) + ",4326";
            return QueryAsync("GetParcelByXY", "xy", xy);
        }

        public static Task<ParcelResult> FindParcelByIdAsync(string parcelId)
        {
            if (string.IsNullOrWhiteSpace(parcelId))
                throw new ArgumentException("Podaj identyfikator działki.", nameof(parcelId));

            return QueryAsync("GetParcelByIdOrNr", "id", parcelId.Trim());
        }

        private static async Task<ParcelResult> QueryAsync(string request, string key, string value)
        {
            string url = Endpoint + "?request=" + Uri.EscapeDataString(request) +
                         "&" + key + "=" + Uri.EscapeDataString(value) +
                         "&result=geom_wkt,teryt,parcel&srid=4326";

            using (var response = await Client.GetAsync(url).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                string[] lines = body.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                int statusOrCount;
                if (lines.Length < 2 || !int.TryParse(lines[0].Trim(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out statusOrCount))
                    throw new InvalidOperationException("ULDK zwrócił nieprawidłową odpowiedź: " +
                                                        (lines.Length == 0 ? body : lines[0]));

                if (request == "GetParcelByIdOrNr")
                {
                    if (statusOrCount == 0)
                        throw new InvalidOperationException("ULDK nie znalazł działki o podanym identyfikatorze.");
                    if (statusOrCount > 1)
                        throw new InvalidOperationException("Podana nazwa i numer wskazują kilka działek. Użyj pełnego identyfikatora TERYT.");
                }
                else if (statusOrCount != 0)
                {
                    throw new InvalidOperationException("ULDK nie znalazł działki pod aktualną pozycją GPS.");
                }

                // ULDK separates requested result attributes with '|'.
                // Some responses may prefix the WKT with an EWKT SRID declaration,
                // e.g. "SRID=4326;POLYGON(...)". Do not split the whole response
                // on semicolons, because that would leave only "SRID=4326".
                string[] fields = lines[1].Split('|');
                string wkt = fields[0].Trim();
                if (wkt.StartsWith("SRID=", StringComparison.OrdinalIgnoreCase))
                {
                    int separator = wkt.IndexOf(';');
                    if (separator >= 0)
                        wkt = wkt.Substring(separator + 1).Trim();
                }

                if (string.IsNullOrWhiteSpace(wkt) ||
                    !(wkt.StartsWith("POLYGON", StringComparison.OrdinalIgnoreCase) ||
                      wkt.StartsWith("MULTIPOLYGON", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("ULDK zwrócił nieobsługiwany format geometrii działki. Odpowiedź: " +
                                                        (fields.Length > 0 ? fields[0].Trim() : lines[1].Trim()));

                return new ParcelResult
                {
                    Wkt = wkt,
                    ParcelId = fields.Length > 1 ? fields[1].Trim() : string.Empty,
                    ParcelNumber = fields.Length > 2 ? fields[2].Trim() : string.Empty
                };
            }
        }

        /// <summary>Unites selected cadastral parcels into one exterior field boundary.</summary>
        public static List<GMap.NET.PointLatLng> MergeAdjacentParcels(IEnumerable<string> parcelWkts)
        {
            if (parcelWkts == null) throw new ArgumentNullException(nameof(parcelWkts));

            var reader = new WKTReader();
            Geometry merged = null;
            int parcelCount = 0;

            foreach (string wkt in parcelWkts)
            {
                if (string.IsNullOrWhiteSpace(wkt)) continue;
                Geometry parcel = reader.Read(wkt);
                if (parcel == null || parcel.IsEmpty || !parcel.IsValid)
                    throw new FormatException("Jedna z działek ma nieprawidłową geometrię.");

                if (!(parcel is Polygon) && !(parcel is MultiPolygon))
                    throw new FormatException("Działka nie jest geometrią poligonową.");

                merged = merged == null ? parcel : merged.Union(parcel);
                parcelCount++;
            }

            if (parcelCount == 0 || merged == null || merged.IsEmpty)
                throw new InvalidOperationException("Nie wybrano żadnej działki.");

            if (!(merged is Polygon))
                throw new InvalidOperationException(
                    "Zaznaczone działki nie tworzą jednego ciągłego obszaru. Wybierz działki stykające się granicami.");

            var boundary = (Polygon)merged;
            if (boundary.NumInteriorRings > 0)
                throw new InvalidOperationException(
                    "Połączenie działek utworzyłoby wewnętrzny otwór. Taki obrys wymaga ręcznej weryfikacji.");

            var result = new List<GMap.NET.PointLatLng>();
            Coordinate[] coordinates = boundary.ExteriorRing.Coordinates;
            for (int i = 0; i < coordinates.Length - 1; i++)
                result.Add(new GMap.NET.PointLatLng(coordinates[i].Y, coordinates[i].X));

            if (result.Count < 3)
                throw new InvalidOperationException("Połączona granica ma zbyt mało punktów.");

            return result;
        }

        /// <summary>Returns the single exterior ring. Complex geometries are rejected to avoid unsafe imports.</summary>
        public static List<List<GMap.NET.PointLatLng>> ParseOuterRings(string wkt)
        {
            if (string.IsNullOrWhiteSpace(wkt)) throw new ArgumentException(nameof(wkt));
            bool multi = wkt.StartsWith("MULTIPOLYGON", StringComparison.OrdinalIgnoreCase);
            bool single = wkt.StartsWith("POLYGON", StringComparison.OrdinalIgnoreCase);
            if (multi)
                throw new FormatException("Działka ma geometrię wieloczęściową. Taki obrys wymaga osobnego sposobu importu.");
            if (!single) throw new FormatException("Nieobsługiwany typ geometrii WKT.");

            int ringDepth = 2;
            int depth = 0;
            int ringCount = 0;
            var rings = new List<List<GMap.NET.PointLatLng>>();
            int start = -1;

            for (int i = 0; i < wkt.Length; i++)
            {
                char ch = wkt[i];
                if (ch == '(')
                {
                    depth++;
                    if (depth == ringDepth) start = i + 1;
                }
                else if (ch == ')')
                {
                    if (depth == ringDepth && start >= 0)
                    {
                        string ringText = wkt.Substring(start, i - start);
                        var points = new List<GMap.NET.PointLatLng>();
                        string[] pairs = ringText.Split(',');
                        foreach (string pair in pairs)
                        {
                            string[] ordinates = pair.Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                            if (ordinates.Length < 2) continue;
                            double x = double.Parse(ordinates[0], CultureInfo.InvariantCulture);
                            double y = double.Parse(ordinates[1], CultureInfo.InvariantCulture);
                            points.Add(new GMap.NET.PointLatLng(y, x));
                        }

                        ringCount++;
                        if (ringCount > 1)
                            throw new FormatException("Działka zawiera wyspy wewnętrzne (otwory). Import takiej geometrii nie jest jeszcze obsługiwany.");
                        if (points.Count >= 4) rings.Add(points);
                        start = -1;
                    }
                    depth--;
                }
            }

            if (rings.Count == 0) throw new FormatException("Geometria działki nie zawiera poprawnego pierścienia.");
            return rings;
        }
    }
}
