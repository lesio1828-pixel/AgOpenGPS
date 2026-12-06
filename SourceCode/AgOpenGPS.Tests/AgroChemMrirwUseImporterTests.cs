using System;
using System.IO;
using System.Text;
using AgOpenGPS;
using NUnit.Framework;

namespace AgOpenGPS.Tests.AgroChem
{
    public class AgroChemMrirwUseImporterTests
    {
        private const string Header =
            "nazwa;NrZezw;TerminZezw;TerminDoSprzedazy;TerminDoStosowania;Rodzaj;" +
            "Substancja_czynna;uprawa;agrofag;dawka;termin;nazwa_grupy;maloobszarowe;" +
            "metody_stosowania;laczne_stosowanie;zastosowanie/uzytkownik;" +
            "srodek_mikrobiologiczny;stosowanie_agrolotnicze";

        private static AgroChemMrirwImportResult Import(string csv)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv)))
                return AgroChemMrirwUseImporter.Import(stream, new DateTime(2026, 12, 6));
        }

        [Test]
        public void ImportsOfficialSearchExportColumnsAndDates()
        {
            const string row =
                "Preparat X;R-123/2026;01-12-2027;01-06-2027;01-12-2027;Fungicyd;" +
                "substancja czynna 250 g;pszenica ozima;septorioza;Maksymalna dawka 1 l/ha;" +
                "BBCH 30-69;ROŚLINY ROLNICZE;;opryskiwanie;;profesjonalne;;";

            AgroChemMrirwImportResult result = Import(Header + "\r\n" + row);

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Records, Has.Count.EqualTo(1));
            Assert.That(result.Records[0].ProductName, Is.EqualTo("Preparat X"));
            Assert.That(result.Records[0].Crop, Is.EqualTo("pszenica ozima"));
            Assert.That(result.Records[0].AuthorizationExpiry, Is.EqualTo(new DateTime(2027, 12, 1)));
            Assert.That(result.Records[0].SourceUrl, Is.EqualTo(AgroChemMrirwUseImporter.SourceUrl));
        }

        [Test]
        public void PreservesQuotedSemicolonAndMultilineDoseText()
        {
            const string row =
                "Preparat X;R-123/2026;01-12-2027;01-06-2027;01-12-2027;Fungicyd;" +
                "substancja;pszenica ozima;septorioza;""Dawka: 1 l/ha; zalecenie\r\nuwaga"";" +
                "BBCH 30-69;ROŚLINY ROLNICZE;;opryskiwanie;;profesjonalne;;";

            AgroChemMrirwImportResult result = Import(Header + "\r\n" + row);

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Records[0].DoseText, Does.Contain("zalecenie"));
            Assert.That(result.Records[0].DoseText, Does.Contain(";"));
        }

        [Test]
        public void RejectsFileWithMissingOfficialColumns()
        {
            AgroChemMrirwImportResult result = Import("nazwa;uprawa;agrofag\r\nPreparat;pszenica;chwast");

            Assert.That(result.Records, Is.Empty);
            Assert.That(result.Errors, Has.Count.EqualTo(1));
            Assert.That(result.Errors[0], Does.Contain("Brak kolumn"));
        }
    }
}
