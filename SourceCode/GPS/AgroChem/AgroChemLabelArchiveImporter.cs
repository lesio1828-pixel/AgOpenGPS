using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using UglyToad.PdfPig;

namespace AgOpenGPS
{
    internal sealed class AgroChemLabelArchiveImportResult
    {
        public int PdfCount { get; set; }
        public int TextCount { get; set; }
        public int EmptyCount { get; set; }
        public int ErrorCount { get; set; }
        public IList<string> Errors { get; set; }
        public long TextCharacters { get; set; }
        public string Folder { get; set; }
    }

    /// <summary>
    /// Extracts searchable text from official MRiRW PDF files. This is a
    /// document-text index only; it deliberately does not convert arbitrary
    /// label prose into legally binding application rules.
    /// </summary>
    internal static class AgroChemLabelArchiveImporter
    {
        private const int MaxEntries = 1000;
        private const long MaxArchiveBytes = 150L * 1024L * 1024L;
        private const long MaxPdfBytes = 30L * 1024L * 1024L;

        public static AgroChemLabelArchiveImportResult Import(string zipPath)
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
                throw new FileNotFoundException("Nie znaleziono archiwum etykiet MRiRW.", zipPath);

            var result = new AgroChemLabelArchiveImportResult { Errors = new List<string>() };
            string root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AgOpenGPS", "AgroChem", "MRiRW", "LabelsText");
            string staging = root + ".new";
            string backup = root + ".old";

            if (File.Exists(zipPath) && new FileInfo(zipPath).Length > MaxArchiveBytes)
                throw new InvalidDataException("Archiwum przekracza limit 150 MB.");

            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);

            try
            {
                using (var archive = ZipFile.OpenRead(zipPath))
                {
                    if (archive.Entries.Count > MaxEntries)
                        throw new InvalidDataException("Archiwum zawiera zbyt wiele pozycji.");

                    int index = 0;
                    long expandedBytes = 0;
                    foreach (var entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name) ||
                            !entry.FullName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (entry.Length <= 0 || entry.Length > MaxPdfBytes)
                            continue;
                        expandedBytes += entry.Length;
                        if (expandedBytes > MaxArchiveBytes)
                            throw new InvalidDataException("Rozpakowana zawartość archiwum przekracza limit 150 MB.");

                        result.PdfCount++;
                        string text;
                        try
                        {
                            text = ExtractPdfText(entry);
                        }
                        catch (Exception ex)
                        {
                            result.ErrorCount++;
                            if (result.Errors.Count < 20)
                                result.Errors.Add(entry.Name + ": " + ex.Message);
                            continue;
                        }
                        if (string.IsNullOrWhiteSpace(text))
                        {
                            result.EmptyCount++;
                            continue;
                        }

                        index++;
                        string baseName = Path.GetFileNameWithoutExtension(entry.Name);
                        string safeName = MakeSafeName(baseName);
                        string outputStem = index.ToString("D4", CultureInfo.InvariantCulture) + "_" + safeName;
                        string outputName = outputStem + ".txt";
                        string originalPdfFolder = Path.Combine(staging, "OriginalPdf");
                        Directory.CreateDirectory(originalPdfFolder);
                        try
                        {
                            using (var source = entry.Open())
                            using (var destination = new FileStream(Path.Combine(originalPdfFolder, outputStem + ".pdf"), FileMode.Create, FileAccess.Write, FileShare.None))
                                source.CopyTo(destination);

                            File.WriteAllText(Path.Combine(staging, outputName), text, new UTF8Encoding(true));
                        }
                        catch (Exception ex)
                        {
                            result.ErrorCount++;
                            if (result.Errors.Count < 20)
                                result.Errors.Add(entry.Name + " (zapis PDF/indeksu): " + ex.Message);
                            continue;
                        }
                        result.TextCount++;
                        result.TextCharacters += text.Length;
                    }
                }

                if (result.TextCount == 0)
                    throw new InvalidDataException("Nie udało się odczytać tekstu z żadnego pliku PDF.");

                string manifest =
                    "Źródło: " + Path.GetFileName(zipPath) + Environment.NewLine +
                    "Data importu: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + Environment.NewLine +
                    "Pliki PDF: " + result.PdfCount.ToString(CultureInfo.InvariantCulture) + Environment.NewLine +
                    "Pliki tekstowe: " + result.TextCount.ToString(CultureInfo.InvariantCulture) + Environment.NewLine +
                    "Puste/nieczytelne: " + result.EmptyCount.ToString(CultureInfo.InvariantCulture) + Environment.NewLine +
                    "Błędy odczytu: " + result.ErrorCount.ToString(CultureInfo.InvariantCulture) + Environment.NewLine +
                    "Liczba znaków: " + result.TextCharacters.ToString(CultureInfo.InvariantCulture) + Environment.NewLine +
                    "Uwaga: indeks pełnotekstowy nie jest automatycznie zweryfikowaną bazą reguł stosowania.";
                File.WriteAllText(Path.Combine(staging, "import-info.txt"), manifest, new UTF8Encoding(true));

                if (Directory.Exists(backup)) Directory.Delete(backup, true);
                if (Directory.Exists(root)) Directory.Move(root, backup);
                Directory.Move(staging, root);
                if (Directory.Exists(backup)) Directory.Delete(backup, true);
                result.Folder = root;
                return result;
            }
            catch
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                if (!Directory.Exists(root) && Directory.Exists(backup)) Directory.Move(backup, root);
                throw;
            }
        }

        private static string ExtractPdfText(ZipArchiveEntry entry)
        {
            using (var source = entry.Open())
            using (var memory = new MemoryStream())
            {
                source.CopyTo(memory);
                memory.Position = 0;
                using (var document = PdfDocument.Open(memory))
                {
                    var pages = new List<string>();
                    foreach (var page in document.GetPages())
                        if (!string.IsNullOrWhiteSpace(page.Text))
                            pages.Add(page.Text);
                    return string.Join(Environment.NewLine + Environment.NewLine, pages);
                }
            }
        }

        private static string MakeSafeName(string value)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var chars = (value ?? "etykieta").Select(c => invalid.Contains(c) || c == '/' || c == '\\' ? '_' : c).ToArray();
            string result = new string(chars).Trim();
            return string.IsNullOrWhiteSpace(result) ? "etykieta" : result;
        }
    }
}