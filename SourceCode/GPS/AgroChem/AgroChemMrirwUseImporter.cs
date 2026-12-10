using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Serialization;

namespace AgOpenGPS
{
    /// <summary>
    /// Imports the public MRiRW use-search export. These records are search
    /// references only; they are not complete labels and cannot approve use.
    /// </summary>
    public sealed class AgroChemMrirwUseRecord
    {
        public string ProductName { get; set; }
        public string AuthorizationNumber { get; set; }
        public DateTime? AuthorizationExpiry { get; set; }
        public DateTime? SaleEndDate { get; set; }
        public DateTime? UseEndDate { get; set; }
        public string ProductType { get; set; }
        public string ActiveSubstance { get; set; }
        public string Crop { get; set; }
        public string Target { get; set; }
        public string DoseText { get; set; }
        public string TimingText { get; set; }
        public string CropGroup { get; set; }
        public string MinorUse { get; set; }
        public string ApplicationMethod { get; set; }
        public string TankMixText { get; set; }
        public string UserType { get; set; }
        public string Microbial { get; set; }
        public string AerialUse { get; set; }
        public DateTime SourceRetrievedOn { get; set; }
        public string SourceUrl { get; set; }
    }

    public sealed class AgroChemMrirwImportResult
    {
        public IList<AgroChemMrirwUseRecord> Records { get; private set; }
        public IList<string> Errors { get; private set; }

        public AgroChemMrirwImportResult()
        {
            Records = new List<AgroChemMrirwUseRecord>();
            Errors = new List<string>();
        }
    }

    public static class AgroChemMrirwUseImporter
    {
        public const string SourceUrl = "https://www.gov.pl/web/rolnictwo/wyszukiwarka-srodkow-ochrony-roslin---zastosowanie";
        private static readonly string[] RequiredHeaders =
        {
            "nazwa", "NrZezw", "TerminZezw", "TerminDoSprzedazy", "TerminDoStosowania",
            "Rodzaj", "Substancja_czynna", "uprawa", "agrofag", "dawka", "termin",
            "nazwa_grupy", "maloobszarowe", "metody_stosowania", "laczne_stosowanie",
            "zastosowanie/uzytkownik", "srodek_mikrobiologiczny", "stosowanie_agrolotnicze"
        };

        public static AgroChemMrirwImportResult ImportXlsx(Stream input, DateTime retrievedOn)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var inspection = AgroChemXlsxInspector.Inspect(input, 250000, 64);
            var failure = new AgroChemMrirwImportResult();
            if (inspection.Errors.Count > 0 && inspection.Sheets.Count == 0)
            {
                foreach (string error in inspection.Errors) failure.Errors.Add(error);
                return failure;
            }

            AgroChemXlsxSheetPreview sourceSheet = null;
            int headerRowIndex = -1;
            foreach (var sheet in inspection.Sheets)
            {
                for (int rowIndex = 0; rowIndex < Math.Min(sheet.Rows.Count, 20); rowIndex++)
                {
                    var names = new HashSet<string>(sheet.Rows[rowIndex].Select(x => (x ?? "").Trim()),
                        StringComparer.OrdinalIgnoreCase);
                    if (RequiredHeaders.All(names.Contains))
                    {
                        sourceSheet = sheet;
                        headerRowIndex = rowIndex;
                        break;
                    }
                }
                if (sourceSheet != null) break;
            }

            if (sourceSheet == null)
            {
                failure.Errors.Add("Nie znaleziono arkusza z kompletem 18 wymaganych kolumn eksportu zastosowań MRiRW.");
                if (inspection.Errors.Count > 0)
                    foreach (string error in inspection.Errors) failure.Errors.Add(error);
                return failure;
            }

            var headerCells = sourceSheet.Rows[headerRowIndex]
                .Select((value, index) => new { Name = (value ?? "").Trim(), Index = index }).ToList();
            var duplicateHeaders = headerCells.Where(x => x.Name.Length > 0)
                .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1).Select(group => group.Key).ToList();
            if (duplicateHeaders.Count > 0)
            {
                failure.Errors.Add("Arkusz XLSX zawiera powtórzone kolumny: " + string.Join(", ", duplicateHeaders));
                return failure;
            }
            var headerMap = headerCells.Where(x => x.Name.Length > 0)
                .ToDictionary(x => x.Name, x => x.Index, StringComparer.OrdinalIgnoreCase);
            var csv = new StringBuilder();
            AppendCsvRow(csv, sourceSheet.Rows[headerRowIndex]);
            for (int rowIndex = headerRowIndex + 1; rowIndex < sourceSheet.Rows.Count; rowIndex++)
            {
                var values = new List<string>(sourceSheet.Rows[rowIndex]);
                int requiredLength = headerMap.Values.Max() + 1;
                while (values.Count < requiredLength) values.Add("");
                foreach (string dateHeader in new[] { "TerminZezw", "TerminDoSprzedazy", "TerminDoStosowania" })
                {
                    int column = headerMap[dateHeader];
                    if (column < values.Count)
                        values[column] = NormalizeExcelDate(values[column]);
                }
                AppendCsvRow(csv, values);
            }

            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv.ToString())))
            {
                var imported = Import(stream, retrievedOn);
                if (imported.Records.Count == 0 && imported.Errors.Count == 0)
                    imported.Errors.Add("Arkusz XLSX nie zawiera rekordów zastosowań.");
                return imported;
            }
        }

        private static string NormalizeExcelDate(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return value ?? "";
            double serial;
            if (double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out serial) &&
                serial >= 1d && serial <= 100000d)
            {
                try { return DateTime.FromOADate(serial).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture); }
                catch (ArgumentException) { return value; }
            }
            return value;
        }

        private static void AppendCsvRow(StringBuilder output, IEnumerable<string> values)
        {
            bool first = true;
            foreach (string raw in values)
            {
                if (!first) output.Append(';');
                first = false;
                string value = raw ?? "";
                if (value.IndexOfAny(new[] { ';', '"', '\r', '\n' }) >= 0)
                    output.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
                else output.Append(value);
            }
            output.Append("\r\n");
        }

        public static AgroChemMrirwImportResult Import(Stream input, DateTime retrievedOn)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var result = new AgroChemMrirwImportResult();
            string csv;
            using (var reader = new StreamReader(input, new UTF8Encoding(false, true), true, 4096, true))
                csv = reader.ReadToEnd();

            IList<IList<string>> rows;
            try { rows = ParseRows(csv); }
            catch (FormatException ex)
            {
                result.Errors.Add("Błąd składni eksportu MRiRW: " + ex.Message);
                return result;
            }

            if (rows.Count == 0)
            {
                result.Errors.Add("Plik eksportu MRiRW jest pusty.");
                return result;
            }

            var headers = rows[0].Select((value, index) => new
            {
                Name = (value ?? "").Trim().TrimStart('\uFEFF'),
                Index = index
            }).ToList();

            if (headers.Any(x => string.IsNullOrWhiteSpace(x.Name)))
            {
                result.Errors.Add("Eksport MRiRW zawiera pustą nazwę kolumny.");
                return result;
            }

            var duplicates = headers.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Where(x => x.Count() > 1).Select(x => x.Key).ToList();
            if (duplicates.Count > 0)
            {
                result.Errors.Add("Powtórzone kolumny: " + string.Join(", ", duplicates));
                return result;
            }

            var map = headers.ToDictionary(x => x.Name, x => x.Index, StringComparer.OrdinalIgnoreCase);
            var missing = RequiredHeaders.Where(x => !map.ContainsKey(x)).ToList();
            if (missing.Count > 0)
            {
                result.Errors.Add("To nie jest rozpoznany eksport zastosowań MRiRW. Brak kolumn: " + string.Join(", ", missing));
                return result;
            }

            for (int i = 1; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.All(string.IsNullOrWhiteSpace)) continue;
                try
                {
                    var item = new AgroChemMrirwUseRecord
                    {
                        ProductName = Get(row, map, "nazwa"),
                        AuthorizationNumber = Get(row, map, "NrZezw"),
                        AuthorizationExpiry = Date(Get(row, map, "TerminZezw")),
                        SaleEndDate = Date(Get(row, map, "TerminDoSprzedazy")),
                        UseEndDate = Date(Get(row, map, "TerminDoStosowania")),
                        ProductType = Get(row, map, "Rodzaj"),
                        ActiveSubstance = Get(row, map, "Substancja_czynna"),
                        Crop = Get(row, map, "uprawa"),
                        Target = Get(row, map, "agrofag"),
                        DoseText = Get(row, map, "dawka"),
                        TimingText = Get(row, map, "termin"),
                        CropGroup = Get(row, map, "nazwa_grupy"),
                        MinorUse = Get(row, map, "maloobszarowe"),
                        ApplicationMethod = Get(row, map, "metody_stosowania"),
                        TankMixText = Get(row, map, "laczne_stosowanie"),
                        UserType = Get(row, map, "zastosowanie/uzytkownik"),
                        Microbial = Get(row, map, "srodek_mikrobiologiczny"),
                        AerialUse = Get(row, map, "stosowanie_agrolotnicze"),
                        SourceRetrievedOn = retrievedOn.Date,
                        SourceUrl = SourceUrl
                    };

                    if (string.IsNullOrWhiteSpace(item.ProductName) ||
                        string.IsNullOrWhiteSpace(item.AuthorizationNumber) ||
                        string.IsNullOrWhiteSpace(item.Crop) ||
                        string.IsNullOrWhiteSpace(item.Target))
                        throw new FormatException("Brak nazwy środka, numeru zezwolenia, uprawy lub agrofaga.");
                    result.Records.Add(item);
                }
                catch (Exception ex)
                {
                    result.Errors.Add("Wiersz " + (i + 1).ToString(CultureInfo.InvariantCulture) + ": " + ex.Message);
                }
            }

            if (result.Records.Count == 0 && result.Errors.Count == 0)
                result.Errors.Add("Eksport nie zawiera rekordów zastosowań.");
            return result;
        }

        private static string Get(IList<string> row, IDictionary<string, int> map, string name)
        {
            int index = map[name];
            return index < row.Count ? (row[index] ?? "").Trim() : "";
        }

        private static DateTime? Date(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            DateTime parsed;
            string[] formats = { "dd-MM-yyyy", "dd.MM.yyyy", "yyyy-MM-dd" };
            if (DateTime.TryParseExact(value.Trim(), formats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out parsed)) return parsed.Date;
            throw new FormatException("Nieprawidłowa data w eksporcie: " + value);
        }

        private static IList<IList<string>> ParseRows(string input)
        {
            var rows = new List<IList<string>>();
            var row = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < input.Length; i++)
            {
                char c = input[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < input.Length && input[i + 1] == '"') { cell.Append('"'); i++; }
                        else quoted = false;
                    }
                    else cell.Append(c);
                    continue;
                }
                if (c == '"' && cell.Length == 0) quoted = true;
                else if (c == ';') { row.Add(cell.ToString()); cell.Clear(); }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < input.Length && input[i + 1] == '\n') i++;
                    row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = new List<string>();
                }
                else cell.Append(c);
            }
            if (quoted) throw new FormatException("Niezamknięte pole tekstowe.");
            if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
            return rows;
        }
    }


    /// <summary>
    /// Extracts product names from the official MRiRW authorization register.
    /// These names are catalogue entries only; they do not imply an approved use.
    /// </summary>
    public static class AgroChemMrirwRegisterImporter
    {
        public static IList<string> ImportXlsx(Stream input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var inspection = AgroChemXlsxInspector.Inspect(input, 250000, 64);
            string[] nameHeaders = { "nazwasrodka", "nazwasrodk ochronyroslin", "nazwasrodkaochronyroslin", "nazwaproduktu" };
            foreach (var sheet in inspection.Sheets)
            {
                int headerRow = -1;
                int nameColumn = -1;
                for (int r = 0; r < Math.Min(sheet.Rows.Count, 40); r++)
                {
                    for (int col = 0; col < sheet.Rows[r].Count; col++)
                    {
                        string header = NormalizeHeader(sheet.Rows[r][col]);
                        if (header.Contains("nazwa") && (header.Contains("srod") || header.Contains("produktu")))
                        {
                            headerRow = r;
                            nameColumn = col;
                            break;
                        }
                    }
                    if (headerRow >= 0) break;
                }

                if (headerRow < 0)
                    continue;

                var names = new List<string>();
                for (int r = headerRow + 1; r < sheet.Rows.Count; r++)
                {
                    if (nameColumn >= sheet.Rows[r].Count) continue;
                    string value = (sheet.Rows[r][nameColumn] ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(value)) continue;
                    string normalized = NormalizeHeader(value);
                    if (normalized.Contains("nazwa") && normalized.Contains("srod")) continue;
                    names.Add(value);
                }
                var distinct = names.Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (distinct.Count > 0) return distinct;
            }

            throw new InvalidOperationException("Nie znaleziono kolumny z nazwami środków w oficjalnym rejestrze MRiRW. Plik został pobrany, ale nie zostanie uznany za zaimportowany.");
        }

        private static string NormalizeHeader(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            var builder = new StringBuilder();
            foreach (char ch in value.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetterOrDigit(ch)) builder.Append(char.ToLowerInvariant(ch));
            }
            return builder.ToString();
        }
    }

    [Serializable]
    public sealed class AgroChemMrirwCatalogData
    {
        public List<AgroChemMrirwUseRecord> Records { get; set; }
        public List<string> ProductNames { get; set; }
        public AgroChemMrirwCatalogData() { Records = new List<AgroChemMrirwUseRecord>(); ProductNames = new List<string>(); }
    }

    public static class AgroChemMrirwCatalog
    {
        private static string CatalogPath
        {
            get
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AgOpenGPS", "AgroChem");
                Directory.CreateDirectory(folder);
                return Path.Combine(folder, "mrirw-use-search.xml");
            }
        }

        public static IList<AgroChemMrirwUseRecord> Load()
        {
            string path = CatalogPath;
            if (!File.Exists(path)) return new List<AgroChemMrirwUseRecord>();
            var serializer = new XmlSerializer(typeof(AgroChemMrirwCatalogData));
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                return ((AgroChemMrirwCatalogData)serializer.Deserialize(stream)).Records;
        }

        public static IList<string> LoadRegisterProducts()
        {
            return LoadData().ProductNames
                .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static IList<string> LoadProducts()
        {
            var data = LoadData();
            return data.ProductNames.Concat(data.Records.Select(x => x.ProductName))
                .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static AgroChemMrirwCatalogData LoadData()
        {
            string path = CatalogPath;
            if (!File.Exists(path)) return new AgroChemMrirwCatalogData();
            var serializer = new XmlSerializer(typeof(AgroChemMrirwCatalogData));
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                return (AgroChemMrirwCatalogData)serializer.Deserialize(stream);
        }

        public static void Replace(IList<AgroChemMrirwUseRecord> records)
        {
            Replace(records, LoadProducts());
        }

        public static void Replace(IList<AgroChemMrirwUseRecord> records, IList<string> productNames)
        {
            if (records == null) throw new ArgumentNullException(nameof(records));
            if (productNames == null) throw new ArgumentNullException(nameof(productNames));
            string path = CatalogPath;
            string temp = path + ".tmp";
            if (File.Exists(path))
            {
                string archiveFolder = Path.Combine(Path.GetDirectoryName(path), "archive");
                Directory.CreateDirectory(archiveFolder);
                string archiveName = "mrirw-use-search-" + DateTime.Now.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) + ".xml";
                File.Copy(path, Path.Combine(archiveFolder, archiveName), false);
            }
            var data = new AgroChemMrirwCatalogData
            {
                Records = new List<AgroChemMrirwUseRecord>(records),
                ProductNames = productNames.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList()
            };
            var serializer = new XmlSerializer(typeof(AgroChemMrirwCatalogData));
            try
            {
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                    serializer.Serialize(stream, data);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
