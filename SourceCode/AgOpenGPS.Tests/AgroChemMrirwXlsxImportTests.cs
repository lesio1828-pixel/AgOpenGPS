using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using AgOpenGPS;
using NUnit.Framework;

namespace AgOpenGPS.Tests.AgroChem
{
    public class AgroChemMrirwXlsxImportTests
    {
        private static readonly string[] Headers =
        {
            "nazwa", "NrZezw", "TerminZezw", "TerminDoSprzedazy", "TerminDoStosowania",
            "Rodzaj", "Substancja_czynna", "uprawa", "agrofag", "dawka", "termin",
            "nazwa_grupy", "maloobszarowe", "metody_stosowania", "laczne_stosowanie",
            "zastosowanie/uzytkownik", "srodek_mikrobiologiczny", "stosowanie_agrolotnicze"
        };

        private static void AddEntry(ZipArchive archive, string name, string content)
        {
            var entry = archive.CreateEntry(name);
            using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                writer.Write(content);
        }

        private static MemoryStream CreateWorkbook()
        {
            var values = new List<string>(Headers)
            {
                "Preparat XLSX", "R-123/2026", "Fungicyd", "substancja czynna 250 g",
                "pszenica ozima", "septorioza", "Maksymalna dawka 1 l/ha",
                "BBCH 30-69", "ROŚLINY ROLNICZE", "", "opryskiwanie", "",
                "profesjonalne", "", ""
            };
            var shared = new StringBuilder();
            shared.Append("<sst xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'>");
            foreach (string value in values)
                shared.Append("<si><t>").Append(System.Security.SecurityElement.Escape(value)).Append("</t></si>");
            shared.Append("</sst>");

            var cells = new StringBuilder();
            for (int i = 0; i < Headers.Length; i++)
            {
                string column = ColumnName(i + 1);
                cells.Append("<c r='").Append(column).Append("1' t='s'><v>").Append(i).Append("</v></c>");
            }

            int valueIndex = Headers.Length;
            for (int i = 0; i < Headers.Length; i++)
            {
                string column = ColumnName(i + 1);
                if (i == 2 || i == 3 || i == 4)
                {
                    DateTime date = i == 2 ? new DateTime(2027, 12, 1) :
                        (i == 3 ? new DateTime(2027, 6, 1) : new DateTime(2027, 12, 1));
                    cells.Append("<c r='").Append(column).Append("2'><v>")
                        .Append((date.ToOADate() - 2d).ToString(CultureInfo.InvariantCulture)).Append("</v></c>");
                }
                else
                {
                    cells.Append("<c r='").Append(column).Append("2' t='s'><v>").Append(valueIndex++).Append("</v></c>");
                }
            }

            var stream = new MemoryStream();
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
            {
                AddEntry(archive, "xl/workbook.xml",
                    "<workbook xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><sheets><sheet name='Zastosowania' sheetId='1' r:id='rId1'/></sheets></workbook>");
                AddEntry(archive, "xl/_rels/workbook.xml.rels",
                    "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId1' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet' Target='worksheets/sheet1.xml'/></Relationships>");
                AddEntry(archive, "xl/sharedStrings.xml", shared.ToString());
                AddEntry(archive, "xl/worksheets/sheet1.xml",
                    "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData><row r='1'>" +
                    cells.ToString().Substring(0, cells.ToString().IndexOf("<c r='A2'", StringComparison.Ordinal)) +
                    "</row><row r='2'>" + cells.ToString().Substring(cells.ToString().IndexOf("<c r='A2'", StringComparison.Ordinal)) +
                    "</row></sheetData></worksheet>");
            }
            stream.Position = 0;
            return stream;
        }

        private static string ColumnName(int number)
        {
            string name = "";
            while (number > 0)
            {
                number--;
                name = (char)('A' + number % 26) + name;
                number /= 26;
            }
            return name;
        }

        [Test]
        public void ImportsOfficial18ColumnWorkbookAndExcelSerialDates()
        {
            using (var stream = CreateWorkbook())
            {
                AgroChemMrirwImportResult result = AgroChemMrirwUseImporter.ImportXlsx(stream, new DateTime(2026, 12, 6));

                Assert.That(result.Errors, Is.Empty);
                Assert.That(result.Records, Has.Count.EqualTo(1));
                Assert.That(result.Records[0].ProductName, Is.EqualTo("Preparat XLSX"));
                Assert.That(result.Records[0].Crop, Is.EqualTo("pszenica ozima"));
                Assert.That(result.Records[0].AuthorizationExpiry, Is.EqualTo(new DateTime(2027, 12, 1)));
                Assert.That(result.Records[0].SaleEndDate, Is.EqualTo(new DateTime(2027, 6, 1)));
                Assert.That(result.Records[0].UseEndDate, Is.EqualTo(new DateTime(2027, 12, 1)));
            }
        }
    }
}
