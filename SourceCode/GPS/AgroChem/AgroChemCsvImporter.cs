using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace AgOpenGPS
{
    /// <summary>
    /// Strict semicolon-delimited CSV importer for reviewed MRiRW use records.
    /// This importer does not download, scrape, or infer label data. The CSV
    /// must be prepared from an identified official source and retain provenance.
    /// </summary>
    public static class AgroChemCsvImporter
    {
        private static readonly string[] RequiredHeaders =
        {
            "AuthorizationNumber", "ProductName", "Crop", "Target", "DoseUnit",
            "MinimumDose", "MaximumDose", "AuthorizationValidFrom", "AuthorizationValidTo",
            "MinimumBbch", "MaximumBbch", "MaximumApplications", "MinimumIntervalDays",
            "PreHarvestIntervalDays", "SourceTitle", "SourceUrl", "SourceRetrievedOn", "LabelVersion"
        };

        public static AgroChemCsvImportResult Import(Stream input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));

            var result = new AgroChemCsvImportResult();
            string csv;
            using (var reader = new StreamReader(input, new UTF8Encoding(false, true), true, 4096, true))
                csv = reader.ReadToEnd();

            IList<IList<string>> rows;
            try
            {
                rows = ParseRows(csv);
            }
            catch (FormatException ex)
            {
                result.Errors.Add("Błąd składni CSV: " + ex.Message);
                return result;
            }

            if (rows.Count == 0)
            {
                result.Errors.Add("Plik CSV jest pusty.");
                return result;
            }

            var headerItems = rows[0].Select((value, index) => new
            {
                Name = (value ?? string.Empty).Trim().TrimStart('\uFEFF'),
                Index = index
            }).ToList();

            if (headerItems.Any(x => string.IsNullOrWhiteSpace(x.Name)))
            {
                result.Errors.Add("Nagłówek CSV zawiera pustą nazwę kolumny.");
                return result;
            }

            var duplicateHeaders = headerItems
                .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToList();
            if (duplicateHeaders.Count > 0)
            {
                result.Errors.Add("Powtórzone nagłówki CSV: " + string.Join(", ", duplicateHeaders));
                return result;
            }

            var headers = headerItems.ToDictionary(x => x.Name, x => x.Index, StringComparer.OrdinalIgnoreCase);
            var missing = RequiredHeaders.Where(x => !headers.ContainsKey(x)).ToList();
            if (missing.Count > 0)
            {
                result.Errors.Add("Brak wymaganych kolumn: " + string.Join(", ", missing));
                return result;
            }

            for (int rowIndex = 1; rowIndex < rows.Count; rowIndex++)
            {
                IList<string> row = rows[rowIndex];
                if (row.All(string.IsNullOrWhiteSpace)) continue;

                try
                {
                    var use = new AgroChemLabelUse
                    {
                        AuthorizationNumber = Get(row, headers, "AuthorizationNumber"),
                        ProductName = Get(row, headers, "ProductName"),
                        Crop = Get(row, headers, "Crop"),
                        Target = Get(row, headers, "Target"),
                        DoseUnit = Get(row, headers, "DoseUnit"),
                        MinimumDose = DecimalOrNull(Get(row, headers, "MinimumDose")),
                        MaximumDose = DecimalOrNull(Get(row, headers, "MaximumDose")),
                        AuthorizationValidFrom = DateOrNull(Get(row, headers, "AuthorizationValidFrom")),
                        AuthorizationValidTo = DateOrNull(Get(row, headers, "AuthorizationValidTo")),
                        MinimumBbch = IntegerOrNull(Get(row, headers, "MinimumBbch")),
                        MaximumBbch = IntegerOrNull(Get(row, headers, "MaximumBbch")),
                        MaximumApplications = IntegerOrNull(Get(row, headers, "MaximumApplications")),
                        MinimumIntervalDays = IntegerOrNull(Get(row, headers, "MinimumIntervalDays")),
                        PreHarvestIntervalDays = IntegerOrNull(Get(row, headers, "PreHarvestIntervalDays")),
                        SourceTitle = Get(row, headers, "SourceTitle"),
                        SourceUrl = Get(row, headers, "SourceUrl"),
                        SourceRetrievedOn = DateOrNull(Get(row, headers, "SourceRetrievedOn")),
                        LabelVersion = Get(row, headers, "LabelVersion")
                    };

                    Validate(use);
                    result.Records.Add(use);
                }
                catch (Exception ex)
                {
                    result.Errors.Add("Wiersz " + (rowIndex + 1).ToString(CultureInfo.InvariantCulture) + ": " + ex.Message);
                }
            }

            return result;
        }

        private static void Validate(AgroChemLabelUse use)
        {
            Require(use.AuthorizationNumber, "numer zezwolenia");
            Require(use.ProductName, "nazwa preparatu");
            Require(use.Crop, "uprawa");
            Require(use.Target, "agrofag/cel");
            Require(use.DoseUnit, "jednostka dawki");
            Require(use.SourceTitle, "tytuł źródła");
            Require(use.LabelVersion, "wersja etykiety");

            if (!use.MinimumDose.HasValue || !use.MaximumDose.HasValue ||
                use.MinimumDose.Value <= 0m || use.MaximumDose.Value < use.MinimumDose.Value)
                throw new FormatException("Nieprawidłowy zakres dawki.");
            if (!use.AuthorizationValidFrom.HasValue || !use.AuthorizationValidTo.HasValue ||
                use.AuthorizationValidTo.Value.Date < use.AuthorizationValidFrom.Value.Date)
                throw new FormatException("Brak lub nieprawidłowy okres ważności zezwolenia.");
            if (!use.MinimumBbch.HasValue || !use.MaximumBbch.HasValue ||
                use.MinimumBbch.Value < 0 || use.MaximumBbch.Value > 99 ||
                use.MaximumBbch.Value < use.MinimumBbch.Value)
                throw new FormatException("Nieprawidłowy zakres BBCH (0–99).");
            if (!use.MaximumApplications.HasValue || use.MaximumApplications.Value < 1)
                throw new FormatException("Maksymalna liczba zabiegów musi wynosić co najmniej 1.");
            if (!use.MinimumIntervalDays.HasValue || use.MinimumIntervalDays.Value < 0)
                throw new FormatException("Brak lub nieprawidłowy minimalny odstęp między zabiegami.");
            if (!use.PreHarvestIntervalDays.HasValue || use.PreHarvestIntervalDays.Value < 0)
                throw new FormatException("Brak lub nieprawidłowy okres karencji.");
            if (!use.SourceRetrievedOn.HasValue)
                throw new FormatException("Brak daty pobrania źródła (YYYY-MM-DD).");

            Uri sourceUri;
            if (!Uri.TryCreate(use.SourceUrl, UriKind.Absolute, out sourceUri) ||
                (sourceUri.Scheme != Uri.UriSchemeHttps && sourceUri.Scheme != Uri.UriSchemeHttp))
                throw new FormatException("SourceUrl musi być pełnym adresem HTTP lub HTTPS.");
        }

        private static void Require(string value, string field)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new FormatException("Brak pola: " + field + ".");
        }

        private static string Get(IList<string> row, IDictionary<string, int> headers, string name)
        {
            int index = headers[name];
            if (index >= row.Count) return string.Empty;
            return (row[index] ?? string.Empty).Trim();
        }

        private static decimal? DecimalOrNull(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            decimal parsed;
            string normalized = value.Trim();
            if (normalized.IndexOf(',') >= 0 && normalized.IndexOf('.') >= 0)
                throw new FormatException("Niejednoznaczny zapis liczby: " + value);
            normalized = normalized.Replace(',', '.');
            if (decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out parsed))
                return parsed;
            throw new FormatException("Nieprawidłowa liczba: " + value);
        }

        private static int? IntegerOrNull(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            int parsed;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                return parsed;
            throw new FormatException("Nieprawidłowa liczba całkowita: " + value);
        }

        private static DateTime? DateOrNull(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            DateTime parsed;
            string[] formats = { "yyyy-MM-dd", "dd.MM.yyyy", "yyyy-MM-ddTHH:mm:ss" };
            if (DateTime.TryParseExact(value, formats, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces, out parsed))
                return parsed.Date;
            throw new FormatException("Nieprawidłowa data (wymagane YYYY-MM-DD): " + value);
        }

        // Handles semicolons inside quoted cells, escaped quotes, CRLF and UTF-8 BOM.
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
                        if (i + 1 < input.Length && input[i + 1] == '"')
                        {
                            cell.Append('"');
                            i++;
                        }
                        else quoted = false;
                    }
                    else cell.Append(c);
                    continue;
                }

                if (c == '"' && cell.Length == 0) quoted = true;
                else if (c == ';')
                {
                    row.Add(cell.ToString());
                    cell.Clear();
                }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < input.Length && input[i + 1] == '\n') i++;
                    row.Add(cell.ToString());
                    cell.Clear();
                    rows.Add(row);
                    row = new List<string>();
                }
                else cell.Append(c);
            }

            if (quoted) throw new FormatException("Niezamknięte pole ujęte w cudzysłów.");
            if (cell.Length > 0 || row.Count > 0)
            {
                row.Add(cell.ToString());
                rows.Add(row);
            }
            return rows;
        }
    }

    public sealed class AgroChemCsvImportResult
    {
        public IList<AgroChemLabelUse> Records { get; private set; }
        public IList<string> Errors { get; private set; }

        public bool IsValid
        {
            get { return Errors.Count == 0 && Records.Count > 0; }
        }

        public AgroChemCsvImportResult()
        {
            Records = new List<AgroChemLabelUse>();
            Errors = new List<string>();
        }
    }
}
