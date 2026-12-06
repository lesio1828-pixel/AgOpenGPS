using System.IO;
using System.Text;
using AgOpenGPS;
using NUnit.Framework;

namespace AgOpenGPS.Tests.AgroChem
{
    public class AgroChemCsvImporterTests
    {
        private const string Header =
            "AuthorizationNumber;ProductName;Crop;Target;DoseUnit;MinimumDose;MaximumDose;" +
            "AuthorizationValidFrom;AuthorizationValidTo;MinimumBbch;MaximumBbch;" +
            "MaximumApplications;MinimumIntervalDays;PreHarvestIntervalDays;" +
            "SourceTitle;SourceUrl;SourceRetrievedOn;LabelVersion";

        private static AgroChemCsvImportResult Import(string csv)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv)))
                return AgroChemCsvImporter.Import(stream);
        }

        [Test]
        public void ImportsValidRecordAndPolishDecimalComma()
        {
            string row =
                "123/2026;Przyklad 250 SC;pszenica ozima;miotla zbozowa;l/ha;0,25;0,5;" +
                "2026-01-01;2027-01-01;21;39;2;14;35;" +
                "Etykieta MRiRW;https://www.gov.pl/;2026-12-06;2026-11";

            AgroChemCsvImportResult result = Import(Header + "\r\n" + row);

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Records, Has.Count.EqualTo(1));
            Assert.That(result.Records[0].MinimumDose, Is.EqualTo(0.25m));
            Assert.That(result.Records[0].MaximumDose, Is.EqualTo(0.5m));
        }

        [Test]
        public void RejectsDuplicateHeaders()
        {
            string duplicateHeader = Header + ";ProductName";
            AgroChemCsvImportResult result = Import(duplicateHeader + "\r\n");

            Assert.That(result.Records, Is.Empty);
            Assert.That(result.Errors, Has.Count.EqualTo(1));
            Assert.That(result.Errors[0], Does.Contain("Powtórzone nagłówki"));
        }

        [Test]
        public void RejectsMissingAuthorizationAndDose()
        {
            string row =
                ";Przyklad 250 SC;pszenica ozima;miotla zbozowa;l/ha;;0,5;" +
                "2026-01-01;2027-01-01;21;39;2;14;35;" +
                "Etykieta MRiRW;https://www.gov.pl/;2026-12-06;2026-11";

            AgroChemCsvImportResult result = Import(Header + "\r\n" + row);

            Assert.That(result.Records, Is.Empty);
            Assert.That(result.Errors, Has.Count.EqualTo(1));
            Assert.That(result.Errors[0], Does.Contain("numer zezwolenia"));
        }
    }
}
