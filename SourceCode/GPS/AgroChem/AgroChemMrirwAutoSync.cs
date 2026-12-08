using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace AgOpenGPS
{
    /// <summary>
    /// Downloads the current official MRiRW use-search workbook and imports it
    /// into the local reference cache. These records are not full product labels.
    /// </summary>
    internal static class AgroChemMrirwAutoSync
    {
        private const string SourcePage = "https://www.gov.pl/web/rolnictwo/wyszukiwarka-srodkow-ochrony-roslin";
        private const string FallbackWorkbook = "https://www.gov.pl/attachment/ac87d1f3-28ad-4d75-b75f-d3801b03ec4d";
        private static readonly HttpClient Client = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient();
            client.Timeout = TimeSpan.FromSeconds(60);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AgOpenGPS-AgroChem/1.0");
            return client;
        }

        public static async Task<IList<AgroChemMrirwUseRecord>> DownloadAndImportAsync()
        {
            string html = await Client.GetStringAsync(SourcePage).ConfigureAwait(false);
            string workbookUrl = FindWorkbookUrl(html) ?? FallbackWorkbook;
            byte[] workbook = await Client.GetByteArrayAsync(workbookUrl).ConfigureAwait(false);
            using (var stream = new System.IO.MemoryStream(workbook))
            {
                var imported = AgroChemMrirwUseImporter.ImportXlsx(stream, DateTime.Today);
                if (imported.Records.Count == 0)
                    throw new InvalidOperationException("MRiRW nie zwróciło rozpoznawalnego arkusza zastosowań. " +
                        string.Join(" | ", imported.Errors.Take(5)));
                return imported.Records;
            }
        }

        private static string FindWorkbookUrl(string html)
        {
            if (string.IsNullOrEmpty(html)) return null;
            var anchors = Regex.Matches(html,
                "<a\\b[^>]*href=[\\\"'](?<href>[^\\\"']+)[\\\"'][^>]*>(?<body>.*?)</a>",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);
            foreach (Match anchor in anchors)
            {
                string body = WebUtility.HtmlDecode(Regex.Replace(anchor.Groups["body"].Value, "<.*?>", " "));
                if (body.IndexOf("Rejestr", StringComparison.OrdinalIgnoreCase) < 0 ||
                    body.IndexOf("zastosowanie", StringComparison.OrdinalIgnoreCase) < 0 ||
                    body.IndexOf(".xlsx", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                string href = WebUtility.HtmlDecode(anchor.Groups["href"].Value);
                if (Uri.TryCreate(href, UriKind.Absolute, out Uri absolute)) return absolute.ToString();
                if (Uri.TryCreate(new Uri(SourcePage), href, out Uri relative)) return relative.ToString();
            }
            return null;
        }
    }
}
