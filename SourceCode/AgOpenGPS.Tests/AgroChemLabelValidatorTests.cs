using System;
using System.Collections.Generic;
using AgOpenGPS;
using NUnit.Framework;

namespace AgOpenGPS.Tests.AgroChem
{
    public class AgroChemLabelValidatorTests
    {
        private static AgroChemLabelUse CompleteUse()
        {
            return new AgroChemLabelUse
            {
                AuthorizationNumber = "123/2026",
                ProductName = "Preparat X",
                Crop = "Pszenica ozima",
                Target = "Miotła zbożowa",
                DoseUnit = "l/ha",
                MinimumDose = 0.5m,
                MaximumDose = 1.0m,
                AuthorizationValidFrom = new DateTime(2026, 1, 1),
                AuthorizationValidTo = new DateTime(2027, 12, 31),
                MinimumBbch = 21,
                MaximumBbch = 39,
                MaximumApplications = 2,
                MinimumIntervalDays = 14,
                PreHarvestIntervalDays = 35,
                SourceTitle = "Etykieta testowa",
                SourceUrl = "https://www.gov.pl/",
                SourceRetrievedOn = new DateTime(2026, 12, 6),
                LabelVersion = "2026-11"
            };
        }

        private static AgroChemValidationRequest ValidRequest()
        {
            return new AgroChemValidationRequest
            {
                ProductName = "Preparat X",
                Crop = "Pszenica ozima",
                Target = "Miotła zbożowa",
                DoseUnit = "l/ha",
                DosePerHa = 0.75m,
                ApplicationDate = new DateTime(2026, 12, 6),
                Bbch = 31,
                PlannedHarvestDate = new DateTime(2027, 2, 1)
            };
        }

        [Test]
        public void UsesSelectedFutureApplicationDateForAuthorizationValidity()
        {
            var request = ValidRequest();
            request.ApplicationDate = new DateTime(2028, 1, 1);
            request.PlannedHarvestDate = new DateTime(2028, 3, 1);

            var result = AgroChemLabelValidator.Validate(request, CompleteUse());

            Assert.That(result.Status, Is.EqualTo("NOT_VERIFIED"));
            Assert.That(result.Issues, Has.Some.Matches<AgroChemValidationIssue>(
                x => x.Code == "AUTHORIZATION_OUT_OF_DATE"));
        }

        [Test]
        public void AcceptsSelectedApplicationDateWithinAuthorizationPeriod()
        {
            var request = ValidRequest();
            request.ApplicationDate = new DateTime(2027, 6, 1);
            request.PlannedHarvestDate = new DateTime(2027, 8, 1);

            var result = AgroChemLabelValidator.Validate(request, CompleteUse());

            Assert.That(result.Issues, Has.None.Matches<AgroChemValidationIssue>(
                x => x.Code == "AUTHORIZATION_OUT_OF_DATE"));
        }

        [Test]
        public void BlocksWhenMinimumIntervalHasNotElapsed()
        {
            var request = ValidRequest();
            request.PreviousApplications = new List<DateTime> { new DateTime(2026, 11, 30) };

            var result = AgroChemLabelValidator.Validate(request, CompleteUse());

            Assert.That(result.Status, Is.EqualTo("NOT_VERIFIED"));
            Assert.That(result.Issues, Has.Some.Matches<AgroChemValidationIssue>(x => x.Code == "INTERVAL_TOO_SHORT"));
        }

        [Test]
        public void BlocksWhenHarvestIsBeforePreHarvestInterval()
        {
            var request = ValidRequest();
            request.PlannedHarvestDate = new DateTime(2026, 12, 20);

            var result = AgroChemLabelValidator.Validate(request, CompleteUse());

            Assert.That(result.Status, Is.EqualTo("NOT_VERIFIED"));
            Assert.That(result.Issues, Has.Some.Matches<AgroChemValidationIssue>(x => x.Code == "PHI_NOT_MET"));
        }
    }
}
