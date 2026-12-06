using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace AgOpenGPS
{
    /// <summary>
    /// Writes a minimal, standards-compliant XLSX workbook without third-party packages.
    /// All GPS points are exported as track observations, not proof of sprayed coverage.
    /// </summary>
    internal static class AgroChemXlsxExporter
    {
        private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        public static void Export(string path, IList<AgroChemRecord> records)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Ścieżka pliku jest wymagana.", nameof(path));
            if (records == null) throw new ArgumentNullException(nameof(records));

            using (var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create, false, Encoding.UTF8))
            {
                WriteTextEntry(archive, "[Content_Types].xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                    "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                    "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                    "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                    "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                    "<Override PartName=\"/xl/worksheets/sheet2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                    "<Override PartName=\"/xl/worksheets/sheet3.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                    "</Types>");

                WriteTextEntry(archive, "_rels/.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                    "</Relationships>");

                WriteTextEntry(archive, "xl/workbook.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<workbook xmlns=\"" + MainNs + "\" xmlns:r=\"" + RelNs + "\"><sheets>" +
                    "<sheet name=\"Zabiegi\" sheetId=\"1\" r:id=\"rId1\"/>" +
                    "<sheet name=\"Dawki i ilosci\" sheetId=\"2\" r:id=\"rId2\"/>" +
                    "<sheet name=\"GPS\" sheetId=\"3\" r:id=\"rId3\"/>" +
                    "</sheets></workbook>");

                WriteTextEntry(archive, "xl/_rels/workbook.xml.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
                    "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet2.xml\"/>" +
                    "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet3.xml\"/>" +
                    "</Relationships>");

                WriteSheet(archive, "xl/worksheets/sheet1.xml", BuildTreatmentRows(records));
                WriteSheet(archive, "xl/worksheets/sheet2.xml", BuildQuantityRows(records));
                WriteSheet(archive, "xl/worksheets/sheet3.xml", BuildGpsRows(records));
            }
        }

        private static List<object[]> BuildTreatmentRows(IList<AgroChemRecord> records)
        {
            var rows = new List<object[]>
            {
                new object[] { "Data zabiegu", "Pole", "Uprawa", "Preparat", "Agrofag / cel", "BBCH", "Planowany zbiór", "Powierzchnia ha", "Metoda pomiaru", "Kontrola etykiety" }
            };
            foreach (var r in records.OrderBy(x => x.DateLocal))
                rows.Add(new object[] { r.DateLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), r.FieldName, r.Crop, r.Product, r.Target,
                    r.Bbch.HasValue ? (object)r.Bbch.Value : "", r.PlannedHarvestDate.HasValue ? r.PlannedHarvestDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "",
                    r.AreaHa, r.AreaMeasurementMethod == "GPS_TRACK_ESTIMATE" ? "Szacunek GPS — bez korekty nakładek" : "Wpis ręczny", r.LabelVerification });
            return rows;
        }

        private static List<object[]> BuildQuantityRows(IList<AgroChemRecord> records)
        {
            var rows = new List<object[]>
            {
                new object[] { "Data zabiegu", "Pole", "Preparat", "Dawka/ha", "Jednostka dawki", "Woda l/ha", "Łączna ilość preparatu (w jednostce dawki)", "Łączna ilość wody l", "Szerokość belki m", "Szerokość robocza m", "Dystans GPS m" }
            };
            foreach (var r in records.OrderBy(x => x.DateLocal))
                rows.Add(new object[] { r.DateLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), r.FieldName, r.Product,
                    r.DosePerHa, r.DoseUnit, r.WaterPerHa, r.TotalProduct, r.TotalWaterLitres, r.BoomWidthMetres,
                    r.EffectiveSprayWidthMetres, r.GpsTrackDistanceMetres });
            return rows;
        }

        private static List<object[]> BuildGpsRows(IList<AgroChemRecord> records)
        {
            var rows = new List<object[]>
            {
                new object[] { "Data zabiegu", "Pole", "Preparat", "Czas punktu", "Latitude", "Longitude", "Nowy odcinek", "Typ danych" }
            };
            foreach (var r in records.OrderBy(x => x.DateLocal))
            {
                if (r.GpsTrack == null) continue;
                foreach (var p in r.GpsTrack)
                    rows.Add(new object[] { r.DateLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), r.FieldName, r.Product,
                        p.TimestampLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), p.Latitude, p.Longitude,
                        p.StartsNewSegment ? "TAK" : "NIE", "Ślad przejazdu GPS — nie potwierdza przepływu cieczy ani pokrycia" });
            }
            return rows;
        }

        private static void WriteSheet(ZipArchive archive, string entryName, IList<object[]> rows)
        {
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            using (var stream = entry.Open())
            using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false }))
            {
                writer.WriteStartDocument(true);
                writer.WriteStartElement("worksheet", MainNs);
                writer.WriteStartElement("sheetData", MainNs);
                for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
                {
                    writer.WriteStartElement("row", MainNs);
                    writer.WriteAttributeString("r", (rowIndex + 1).ToString(CultureInfo.InvariantCulture));
                    for (int colIndex = 0; colIndex < rows[rowIndex].Length; colIndex++)
                    {
                        object value = rows[rowIndex][colIndex];
                        if (value == null) continue;
                        string cellRef = ColumnName(colIndex + 1) + (rowIndex + 1).ToString(CultureInfo.InvariantCulture);
                        writer.WriteStartElement("c", MainNs);
                        writer.WriteAttributeString("r", cellRef);
                        if (IsNumeric(value))
                        {
                            writer.WriteElementString("v", MainNs, Convert.ToString(value, CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            writer.WriteAttributeString("t", "inlineStr");
                            writer.WriteStartElement("is", MainNs);
                            writer.WriteStartElement("t", MainNs);
                            writer.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
                            writer.WriteString(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
                            writer.WriteEndElement();
                            writer.WriteEndElement();
                        }
                        writer.WriteEndElement();
                    }
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
        }

        private static bool IsNumeric(object value)
        {
            return value is byte || value is short || value is int || value is long ||
                value is float || value is double || value is decimal;
        }

        private static string ColumnName(int column)
        {
            var result = new StringBuilder();
            while (column > 0)
            {
                column--;
                result.Insert(0, (char)('A' + (column % 26)));
                column /= 26;
            }
            return result.ToString();
        }

        private static void WriteTextEntry(ZipArchive archive, string name, string content)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            using (var stream = entry.Open())
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(content);
        }
    }
}
