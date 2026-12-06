using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace AgOpenGPS
{
    public sealed class AgroChemXlsxSheetPreview
    {
        public string Name { get; set; }
        public IList<IList<string>> Rows { get; set; }
        public AgroChemXlsxSheetPreview()
        {
            Rows = new List<IList<string>>();
        }
    }

    public sealed class AgroChemXlsxInspectionResult
    {
        public IList<AgroChemXlsxSheetPreview> Sheets { get; private set; }
        public IList<string> Errors { get; private set; }
        public AgroChemXlsxInspectionResult()
        {
            Sheets = new List<AgroChemXlsxSheetPreview>();
            Errors = new List<string>();
        }
    }

    /// <summary>
    /// Read-only XLSX structure inspector. It previews worksheet names and cells;
    /// it deliberately does not map or import agricultural label data.
    /// </summary>
    public static class AgroChemXlsxInspector
    {
        private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

        public static AgroChemXlsxInspectionResult Inspect(Stream input, int maxRows = 8, int maxColumns = 20)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            if (maxRows < 1 || maxColumns < 1) throw new ArgumentOutOfRangeException();
            var result = new AgroChemXlsxInspectionResult();

            try
            {
                using (var archive = new ZipArchive(input, ZipArchiveMode.Read, true))
                {
                    var workbookEntry = archive.GetEntry("xl/workbook.xml");
                    var relsEntry = archive.GetEntry("xl/_rels/workbook.xml.rels");
                    if (workbookEntry == null || relsEntry == null)
                    {
                        result.Errors.Add("Plik nie zawiera prawidłowej struktury skoroszytu XLSX.");
                        return result;
                    }

                    XDocument workbook = ReadXml(workbookEntry);
                    XDocument relationships = ReadXml(relsEntry);
                    var targets = relationships.Root.Elements(PackageRelNs + "Relationship")
                        .Where(x => (string)x.Attribute("Id") != null)
                        .ToDictionary(x => (string)x.Attribute("Id"), x => ResolveWorksheetPath((string)x.Attribute("Target")),
                            StringComparer.Ordinal);

                    var sharedStrings = ReadSharedStrings(archive);
                    foreach (var sheet in workbook.Descendants(MainNs + "sheet"))
                    {
                        string name = (string)sheet.Attribute("name") ?? "(bez nazwy)";
                        string relId = (string)sheet.Attribute(RelNs + "id");
                        if (string.IsNullOrEmpty(relId) || !targets.ContainsKey(relId))
                        {
                            result.Errors.Add("Nie można odnaleźć pliku arkusza: " + name);
                            continue;
                        }

                        var entry = archive.GetEntry(targets[relId]);
                        if (entry == null)
                        {
                            result.Errors.Add("Brak danych arkusza: " + name);
                            continue;
                        }

                        var preview = new AgroChemXlsxSheetPreview { Name = name };
                        XDocument sheetXml = ReadXml(entry);
                        foreach (var row in sheetXml.Descendants(MainNs + "sheetData").Elements(MainNs + "row").Take(maxRows))
                        {
                            var values = Enumerable.Repeat("", maxColumns).ToArray();
                            foreach (var cell in row.Elements(MainNs + "c"))
                            {
                                string reference = (string)cell.Attribute("r") ?? "";
                                int column = ColumnIndex(reference);
                                if (column < 0 || column >= maxColumns) continue;
                                values[column] = CellValue(cell, sharedStrings);
                            }
                            int last = Array.FindLastIndex(values, x => !string.IsNullOrEmpty(x));
                            preview.Rows.Add(values.Take(Math.Max(1, last + 1)).ToList());
                        }
                        result.Sheets.Add(preview);
                    }
                }
            }
            catch (InvalidDataException ex)
            {
                result.Errors.Add("Nieprawidłowy plik XLSX: " + ex.Message);
            }
            catch (System.Xml.XmlException ex)
            {
                result.Errors.Add("Nie można odczytać struktury XLSX: " + ex.Message);
            }
            catch (Exception ex)
            {
                result.Errors.Add("Błąd odczytu XLSX: " + ex.Message);
            }

            if (result.Sheets.Count == 0 && result.Errors.Count == 0)
                result.Errors.Add("Skoroszyt nie zawiera arkuszy.");
            return result;
        }

        private static XDocument ReadXml(ZipArchiveEntry entry)
        {
            using (var stream = entry.Open())
            {
                var settings = new System.Xml.XmlReaderSettings
                {
                    DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                    XmlResolver = null
                };
                using (var reader = System.Xml.XmlReader.Create(stream, settings))
                    return XDocument.Load(reader);
            }
        }

        private static IList<string> ReadSharedStrings(ZipArchive archive)
        {
            var values = new List<string>();
            var entry = archive.GetEntry("xl/sharedStrings.xml");
            if (entry == null) return values;
            XDocument doc = ReadXml(entry);
            foreach (var item in doc.Descendants(MainNs + "si"))
                values.Add(string.Concat(item.Descendants(MainNs + "t").Select(x => (string)x ?? "")));
            return values;
        }

        private static string CellValue(XElement cell, IList<string> sharedStrings)
        {
            string type = (string)cell.Attribute("t");
            if (type == "inlineStr")
                return string.Concat(cell.Descendants(MainNs + "t").Select(x => (string)x ?? ""));
            var value = cell.Element(MainNs + "v");
            if (value == null) return "";
            string raw = value.Value;
            if (type == "s")
            {
                int index;
                if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out index) &&
                    index >= 0 && index < sharedStrings.Count) return sharedStrings[index];
                return "";
            }
            if (type == "b") return raw == "1" ? "TRUE" : "FALSE";
            return raw;
        }

        private static int ColumnIndex(string cellReference)
        {
            int value = 0;
            int letters = 0;
            foreach (char c in cellReference)
            {
                if (c < 'A' || c > 'Z')
                {
                    if (c >= 'a' && c <= 'z') value = value * 26 + (char.ToUpperInvariant(c) - 'A' + 1);
                    else break;
                    letters++;
                }
                else
                {
                    value = value * 26 + (c - 'A' + 1);
                    letters++;
                }
            }
            return letters == 0 ? -1 : value - 1;
        }

        private static string ResolveWorksheetPath(string target)
        {
            if (string.IsNullOrEmpty(target)) return "";
            target = target.Replace('\\', '/');
            if (target.StartsWith("/", StringComparison.Ordinal)) return target.TrimStart('/');
            if (target.StartsWith("xl/", StringComparison.Ordinal)) return target;
            return "xl/" + target;
        }
    }
}
