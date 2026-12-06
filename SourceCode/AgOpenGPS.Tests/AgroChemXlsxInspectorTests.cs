using System.IO;
using System.IO.Compression;
using System.Text;
using AgOpenGPS;
using NUnit.Framework;

namespace AgOpenGPS.Tests.AgroChem
{
    public class AgroChemXlsxInspectorTests
    {
        private static void AddEntry(ZipArchive archive, string name, string content)
        {
            var entry = archive.CreateEntry(name);
            using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                writer.Write(content);
        }

        [Test]
        public void ReadsSheetNamesAndSharedStringHeadersWithoutImporting()
        {
            using (var stream = new MemoryStream())
            {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
                {
                    AddEntry(archive, "xl/workbook.xml",
                        "<workbook xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><sheets><sheet name='Zastosowania' sheetId='1' r:id='rId1'/></sheets></workbook>");
                    AddEntry(archive, "xl/_rels/workbook.xml.rels",
                        "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId1' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet' Target='worksheets/sheet1.xml'/></Relationships>");
                    AddEntry(archive, "xl/sharedStrings.xml",
                        "<sst xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><si><t>Preparat</t></si><si><t>Uprawa</t></si></sst>");
                    AddEntry(archive, "xl/worksheets/sheet1.xml",
                        "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData><row r='1'><c r='A1' t='s'><v>0</v></c><c r='B1' t='s'><v>1</v></c><c r='C1' t='inlineStr'><is><t>Agrofag</t></is></c></row></sheetData></worksheet>");
                }
                stream.Position = 0;

                AgroChemXlsxInspectionResult result = AgroChemXlsxInspector.Inspect(stream);

                Assert.That(result.Errors, Is.Empty);
                Assert.That(result.Sheets, Has.Count.EqualTo(1));
                Assert.That(result.Sheets[0].Name, Is.EqualTo("Zastosowania"));
                Assert.That(result.Sheets[0].Rows[0][0], Is.EqualTo("Preparat"));
                Assert.That(result.Sheets[0].Rows[0][1], Is.EqualTo("Uprawa"));
                Assert.That(result.Sheets[0].Rows[0][2], Is.EqualTo("Agrofag"));
            }
        }

        [Test]
        public void RejectsNonXlsxStreamWithClearError()
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes("not an xlsx")))
            {
                AgroChemXlsxInspectionResult result = AgroChemXlsxInspector.Inspect(stream);
                Assert.That(result.Sheets, Is.Empty);
                Assert.That(result.Errors, Is.Not.Empty);
            }
        }
    }
}
