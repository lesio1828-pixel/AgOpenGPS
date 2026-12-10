using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace AgOpenGPS
{
    internal sealed class AgroChemMrirwDownloadProgress
    {
        public string Stage { get; set; }
        public long BytesReceived { get; set; }
        public long? TotalBytes { get; set; }
    }

    internal sealed class AgroChemMrirwBundleResult
    {
        public IList<AgroChemMrirwUseRecord> UseRecords { get; set; }
        public IList<string> ProductNames { get; set; }
        public int RegisterProductCount { get; set; }
        public string RegisterImportError { get; set; }
        public string Folder { get; set; }
        public long UseWorkbookBytes { get; set; }
        public long RegisterWorkbookBytes { get; set; }
        public long LabelsArchiveBytes { get; set; }
        public int LabelPdfCount { get; set; }
        public int LabelTextCount { get; set; }
        public int LabelEmptyCount { get; set; }
        public int LabelErrorCount { get; set; }
        public long LabelTextCharacters { get; set; }
        public string LabelIndexError { get; set; }
    }

    /// <summary>
    /// Downloads the three official MRiRW source packages. Only the use-search
    /// workbook is converted into searchable records; the register workbook
    /// and official label/decision archive are retained intact as source files.
    /// </summary>
    internal static class AgroChemMrirwAutoSync
    {
        private const string UsePage = "https://www.gov.pl/web/rolnictwo/wyszukiwarka-srodkow-ochrony-roslin.";
        private const string RegisterPage = "https://www.gov.pl/web/rolnictwo/rejestr-rodkow-ochrony-roslin";
        private const string LabelsPage = "https://www.gov.pl/web/rolnictwo/rejestr-rodkow-ochrony-roslin";
        private static readonly HttpClient Client = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient();
            // MRiRW label archives can be large and gov.pl may respond slowly on mobile connections.
            client.Timeout = TimeSpan.FromMinutes(15);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AgOpenGPS-AgroChem/1.1");
            return client;
        }

        public static async Task<IList<AgroChemMrirwUseRecord>> DownloadAndImportAsync()
        {
            var result = await DownloadFullBundleAsync().ConfigureAwait(false);
            return result.UseRecords;
        }

        public static async Task<AgroChemMrirwBundleResult> DownloadFullBundleAsync(IProgress<AgroChemMrirwDownloadProgress> progress = null)
        {
            Report(progress, "Łączenie ze stroną wyszukiwarki MRiRW…");
            string useHtml = await DownloadWithRetryAsync(
                () => Client.GetStringAsync(UsePage), "strony wyszukiwarki MRiRW").ConfigureAwait(false);
            Report(progress, "Pobieranie strony rejestru MRiRW…");
            string registerHtml = await DownloadWithRetryAsync(
                () => Client.GetStringAsync(RegisterPage), "strony rejestru MRiRW").ConfigureAwait(false);

            Uri useUri = FindAttachment(useHtml, UsePage, ".xlsx", "Rejestr_zastosowanie");
            Uri registerUri = FindAttachment(registerHtml, RegisterPage, ".xlsx", "rejestr_sor");
            Uri labelsUri = FindAttachment(registerHtml, LabelsPage, ".zip", "etykiety");

            byte[] useBytes = await DownloadCheckedAsync(useUri, ".xlsx", "Pobieranie bazy zastosowań MRiRW", progress).ConfigureAwait(false);
            byte[] registerBytes = await DownloadCheckedAsync(registerUri, ".xlsx", "Pobieranie rejestru środków MRiRW", progress).ConfigureAwait(false);
            byte[] labelsBytes = await DownloadCheckedAsync(labelsUri, ".zip", "Pobieranie archiwum etykiet MRiRW", progress).ConfigureAwait(false);

            Report(progress, "Odczytywanie bazy zastosowań i zapisywanie plików…");

            AgroChemMrirwImportResult imported;
            using (var stream = new MemoryStream(useBytes, false))
                imported = AgroChemMrirwUseImporter.ImportXlsx(stream, DateTime.Today);
            IList<string> registerProducts;
            using (var stream = new MemoryStream(registerBytes, false))
                registerProducts = AgroChemMrirwRegisterImporter.ImportXlsx(stream);
            if (imported.Records.Count == 0)
                throw new InvalidOperationException("Pobrano plik zastosowań MRiRW, ale nie udało się odczytać rekordów. " +
                    string.Join(" | ", imported.Errors.Take(8)));

            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AgOpenGPS", "AgroChem", "MRiRW");
            Directory.CreateDirectory(folder);
            SaveSourceFile(folder, "Rejestr_zastosowanie.xlsx", useBytes);
            SaveSourceFile(folder, "Rejestr_srodkow.xlsx", registerBytes);
            SaveSourceFile(folder, "Etykiety_zezwolenia_decyzje.zip", labelsBytes);

            var labelIndex = new AgroChemLabelArchiveImportResult();
            string labelIndexError = null;
            string labelsArchivePath = Path.Combine(folder, "Etykiety_zezwolenia_decyzje.zip");
            try
            {
                Report(progress, "Indeksowanie dokumentów PDF z archiwum MRiRW…");
                labelIndex = AgroChemLabelArchiveImporter.Import(labelsArchivePath);
            }
            catch (Exception ex)
            {
                // A failed PDF extraction must not discard the successfully downloaded
                // official source files or the new use-search workbook.
                labelIndexError = ex.Message;
            }

            string metadata = "Pobrano: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) +
                Environment.NewLine + "Źródło zastosowań: " + useUri.AbsoluteUri +
                Environment.NewLine + "Źródło rejestru: " + registerUri.AbsoluteUri +
                Environment.NewLine + "Źródło etykiet i decyzji: " + labelsUri.AbsoluteUri +
                Environment.NewLine + "Rekordy zastosowań odczytane: " + imported.Records.Count.ToString(CultureInfo.InvariantCulture) +
                Environment.NewLine + "Nazwy środków z pełnego rejestru: " + registerProducts.Count.ToString(CultureInfo.InvariantCulture) +
                Environment.NewLine + "Rejestr i archiwum etykiet zachowano w oryginalnej postaci." +
                Environment.NewLine;
            File.WriteAllText(Path.Combine(folder, "aktualizacja.txt"), metadata, new UTF8Encoding(true));

            Report(progress, "Aktualizacja MRiRW zakończona.");
            return new AgroChemMrirwBundleResult
            {
                UseRecords = imported.Records,
                ProductNames = registerProducts,
                RegisterProductCount = registerProducts.Count,
                Folder = folder,
                UseWorkbookBytes = useBytes.LongLength,
                RegisterWorkbookBytes = registerBytes.LongLength,
                LabelsArchiveBytes = labelsBytes.LongLength,
                LabelPdfCount = labelIndex.PdfCount,
                LabelTextCount = labelIndex.TextCount,
                LabelEmptyCount = labelIndex.EmptyCount,
                LabelErrorCount = labelIndex.ErrorCount,
                LabelTextCharacters = labelIndex.TextCharacters,
                LabelIndexError = labelIndexError
            };
        }

        private static Uri FindAttachment(string html, string pageUrl, string extension, string nameHint)
        {
            // Gov.pl attachment titles can contain invisible Unicode formatting
            // characters (for example zero-width spaces) inside file names.
            // Normalize both visible text and href before matching.
            string normalizedHint = NormalizeAttachmentText(nameHint);
            string normalizedExtension = NormalizeAttachmentText(extension);
            var anchors = Regex.Matches(html, "<a\\b(?<attrs>[^>]*)>(?<body>.*?)</a>",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);
            foreach (Match anchor in anchors)
            {
                string body = Regex.Replace(anchor.Groups["body"].Value, "<.*?>", " ");
                body = WebUtility.HtmlDecode(body).Replace('\u00a0', ' ');
                string attrs = anchor.Groups["attrs"].Value;
                Match href = Regex.Match(attrs, "\\bhref\\s*=\\s*[\\\"'](?<url>[^\\\"']+)[\\\"']",
                    RegexOptions.IgnoreCase);
                if (!href.Success) continue;

                string decoded = WebUtility.HtmlDecode(href.Groups["url"].Value);
                string searchable = NormalizeAttachmentText(body + " " + decoded + " " + attrs);
                if (searchable.IndexOf(normalizedHint, StringComparison.Ordinal) < 0 ||
                    searchable.IndexOf(normalizedExtension, StringComparison.Ordinal) < 0)
                    continue;

                Uri resolved;
                if (Uri.TryCreate(new Uri(pageUrl), decoded, out resolved) &&
                    (resolved.Host.Equals("www.gov.pl", StringComparison.OrdinalIgnoreCase) ||
                     resolved.Host.Equals("gov.pl", StringComparison.OrdinalIgnoreCase)))
                    return resolved;
            }

            throw new InvalidOperationException("Na oficjalnej stronie MRiRW nie znaleziono załącznika " +
                nameHint + " (" + extension + "). Sprawdzono tekst linku i adres pliku po usunięciu niewidocznych znaków. " +
                "Strona mogła zmienić nazwę lub sposób publikacji załącznika.");
        }

        private static string NormalizeAttachmentText(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var builder = new StringBuilder(value.Length);
            foreach (char character in value.Normalize(NormalizationForm.FormD))
            {
                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(character);
                if (category == UnicodeCategory.Format ||
                    category == UnicodeCategory.NonSpacingMark ||
                    char.IsWhiteSpace(character))
                    continue;
                builder.Append(char.ToLowerInvariant(character));
            }
            return builder.ToString().Normalize(NormalizationForm.FormC);
        }


        private static async Task<T> DownloadWithRetryAsync<T>(Func<Task<T>> operation, string description)
        {
            const int maximumAttempts = 3;
            Exception lastError = null;
            for (int attempt = 1; attempt <= maximumAttempts; attempt++)
            {
                try
                {
                    return await operation().ConfigureAwait(false);
                }
                catch (TaskCanceledException ex)
                {
                    lastError = ex;
                }
                catch (HttpRequestException ex)
                {
                    lastError = ex;
                }

                if (attempt < maximumAttempts)
                    await Task.Delay(TimeSpan.FromSeconds(attempt * 3)).ConfigureAwait(false);
            }

            throw new TimeoutException(
                "Pobieranie " + description + " zostało przerwane mimo " +
                maximumAttempts.ToString(CultureInfo.InvariantCulture) +
                " prób. Sprawdź połączenie internetowe i ponów aktualizację. Szczegóły: " +
                (lastError == null ? "brak" : lastError.Message), lastError);
        }

        private static void Report(IProgress<AgroChemMrirwDownloadProgress> progress, string stage)
        {
            if (progress != null)
                progress.Report(new AgroChemMrirwDownloadProgress { Stage = stage });
        }

        private static async Task<byte[]> DownloadCheckedAsync(
            Uri uri, string extension, string stage, IProgress<AgroChemMrirwDownloadProgress> progress)
        {
            byte[] bytes = await DownloadWithRetryAsync(async () =>
            {
                using (var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    long? total = response.Content.Headers.ContentLength;
                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new MemoryStream())
                    {
                        byte[] buffer = new byte[64 * 1024];
                        long received = 0;
                        int read;
                        if (progress != null)
                            progress.Report(new AgroChemMrirwDownloadProgress { Stage = stage, BytesReceived = 0, TotalBytes = total });
                        while ((read = await input.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                        {
                            received += read;
                            if (received > 150L * 1024L * 1024L)
                                throw new InvalidDataException("Plik MRiRW przekracza limit bezpieczeństwa 150 MB.");
                            output.Write(buffer, 0, read);
                            if (progress != null)
                                progress.Report(new AgroChemMrirwDownloadProgress { Stage = stage, BytesReceived = received, TotalBytes = total });
                        }
                        return output.ToArray();
                    }
                }
            }, "pliku " + extension + " z MRiRW").ConfigureAwait(false);

            if (bytes == null || bytes.Length < 4 || bytes[0] != 0x50 || bytes[1] != 0x4b)
                throw new InvalidDataException("Pobrany załącznik nie jest poprawnym plikiem XLSX/ZIP: " + uri.AbsoluteUri);
            return bytes;
        }

        private static void SaveSourceFile(string folder, string fileName, byte[] bytes)
        {
            string path = Path.Combine(folder, fileName);
            string temporary = path + ".tmp";
            string archiveFolder = Path.Combine(folder, "archive");
            Directory.CreateDirectory(archiveFolder);
            if (File.Exists(path))
            {
                string archived = Path.Combine(archiveFolder,
                    Path.GetFileNameWithoutExtension(fileName) + "-" +
                    DateTime.Now.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) +
                    Path.GetExtension(fileName));
                File.Copy(path, archived, false);
            }
            try
            {
                File.WriteAllBytes(temporary, bytes);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
