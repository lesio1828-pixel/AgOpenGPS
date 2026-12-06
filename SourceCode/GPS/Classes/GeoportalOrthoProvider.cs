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
    /// GUGiK standard orthophotomap WMTS provider (Web Mercator tile matrix).
    /// </summary>
    internal sealed class GeoportalOrthoProvider : GMapProvider
    {
        private static readonly Guid ProviderId = new Guid("8F56C36A-7B7B-4B15-9A8B-2D58E9A30F01");

        public static readonly GeoportalOrthoProvider Instance = new GeoportalOrthoProvider();
        private const string Endpoint = "https://mapy.geoportal.gov.pl/wss/service/PZGIK/ORTO/WMTS/StandardResolution";

        private GMapProvider[] overlays;

        private GeoportalOrthoProvider()
        {
            MaxZoom = 19;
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
            // WMTS EPSG:3857 uses a 2^zoom square tile matrix. Reject invalid
            // coordinates before constructing a request to the public service.
            if (zoom < 0 || zoom > MaxZoom)
                return null;

            long tileCount = 1L << zoom;
            if (pos.X < 0 || pos.Y < 0 || pos.X >= tileCount || pos.Y >= tileCount)
                return null;

            string url = string.Format(CultureInfo.InvariantCulture,
                Endpoint + "?SERVICE=WMTS&REQUEST=GetTile&VERSION=1.0.0" +
                "&LAYER=ORTOFOTOMAPA&STYLE=default&FORMAT=image/jpeg" +
                "&TILEMATRIXSET=EPSG:3857&TILEMATRIX=EPSG:3857:{0}" +
                "&TILEROW={1}&TILECOL={2}",
                zoom, pos.Y, pos.X);

            return GetTileImageUsingHttp(url);
        }
    }
}
