using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using GMap.NET;
using GMap.NET.MapProviders;
using GMap.NET.Projections;

namespace AgOpenGPS
{
    /// <summary>
    /// GUGiK standard orthophotomap WMS provider requested in Web Mercator.
    /// The WMS service supports EPSG:3857, which matches GMap.NET's tile grid.
    /// </summary>
    internal sealed class GeoportalOrthoProvider : GMapProvider
    {
        private static readonly Guid ProviderId = new Guid("8F56C36A-7B7B-4B15-9A8B-2D58E9A30F01");

        public static readonly GeoportalOrthoProvider Instance = new GeoportalOrthoProvider();
        private const string Endpoint = "https://mapy.geoportal.gov.pl/wss/service/PZGIK/ORTO/WMS/StandardResolution";
        private const double WebMercatorHalfWorld = 20037508.342789244;
        private const int TileSize = 256;

        private GMapProvider[] overlays;

        private GeoportalOrthoProvider()
        {
            MaxZoom = 23;
        }

        public override Guid Id { get { return ProviderId; } }
        public override string Name { get { return "GUGiK Ortofotomapa"; } }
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
            // GMap.NET 2.1.7 exposes its provider registry as a private static dictionary.
            // Registering here keeps the custom provider compatible with the library version
            // already used by AgOpenGPS 6.8.6.
            FieldInfo field = typeof(GMapProviders).GetField("DbHash",
                BindingFlags.Static | BindingFlags.NonPublic);
            var providers = field == null ? null : field.GetValue(null) as Dictionary<int, GMapProvider>;
            if (providers == null)
                throw new InvalidOperationException("Nie można zarejestrować dostawcy mapy Geoportal w GMap.NET.");

            if (!providers.ContainsKey(Instance.DbId))
                providers.Add(Instance.DbId, Instance);
        }

        public override PureImage GetTileImage(GPoint pos, int zoom)
        {
            // GMap.NET uses XYZ Web Mercator tile coordinates. Request the same
            // square extent from GUGiK WMS in EPSG:3857 so no raster reprojection
            // or geographic approximation is needed on the client.
            if (zoom < 0 || zoom > MaxZoom)
                return null;

            long tileCount = 1L << zoom;
            if (pos.X < 0 || pos.Y < 0 || pos.X >= tileCount || pos.Y >= tileCount)
                return null;

            double tileSpan = (WebMercatorHalfWorld * 2.0) / tileCount;
            double minX = -WebMercatorHalfWorld + (pos.X * tileSpan);
            double maxX = minX + tileSpan;
            double maxY = WebMercatorHalfWorld - (pos.Y * tileSpan);
            double minY = maxY - tileSpan;

            string url = string.Format(CultureInfo.InvariantCulture,
                Endpoint + "?SERVICE=WMS&VERSION=1.3.0&REQUEST=GetMap" +
                "&LAYERS=Raster&STYLES=default&FORMAT=image/jpeg" +
                "&CRS=EPSG:3857&BBOX={0},{1},{2},{3}&WIDTH={4}&HEIGHT={4}",
                minX, minY, maxX, maxY, TileSize);

            return GetTileImageUsingHttp(url);
        }
    }
}
