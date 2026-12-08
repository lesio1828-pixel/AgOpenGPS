using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;\nusing System.Text;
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

            // The official MRiRW page embeds the current source CSV in its
            // page data object. Prefer this live payload over a guessed XLSX URL.
            Match dataMatch = Regex.Match(html,
                "\\"data\\"\\s*:\\s*\\"(?<data>(?:\\\\.|[^\\\"\\\\])*)\\"",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!dataMatch.Success)
                throw new InvalidOperationException("Na stronie MRiRW nie znaleziono osadzonego pliku źródłowego CSV.");

            string csv;
            try { csv = Regex.Unescape(dataMatch.Groups["data"].Value); }
            catch (ArgumentException ex)
            {
                throw new InvalidOperationException("Nie można odkodować danych źródłowych MRiRW.", ex);
            }

            using (var stream = new System.IO.MemoryStream(Encoding.UTF8.GetBytes(csv)))
            {
                var imported = AgroChemMrirwUseImporter.Import(stream, DateTime.Today);
                if (imported.Records.Count == 0)
                    throw new InvalidOperationException("MRiRW zwróciło dane w nieobsługiwanym formacie. " +
                        string.Join(" | ", imported.Errors.Take(5)));
                return imported.Records;
            }
        }


    }
}
