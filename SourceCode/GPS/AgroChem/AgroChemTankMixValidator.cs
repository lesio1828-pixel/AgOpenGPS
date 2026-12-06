using System;
using System.Collections.Generic;

namespace AgOpenGPS
{
    public sealed class AgroChemTankMixProduct
    {
        public string ProductName { get; set; }
        public string AuthorizationNumber { get; set; }
    }

    public sealed class AgroChemTankMixResult
    {
        public string Status { get; internal set; }
        public string Message { get; internal set; }
        public string EvidenceSource { get; internal set; }
    }

    /// <summary>
    /// Conservative tank-mix check. Separate authorizations for two products
    /// are not evidence that the products may be mixed. Until AgroChem has a
    /// reviewed, combination-specific evidence source, it must return unknown.
    /// </summary>
    public static class AgroChemTankMixValidator
    {
        public static AgroChemTankMixResult Validate(
            IList<AgroChemTankMixProduct> products,
            string combinationEvidenceSource,
            bool evidenceReviewedByOperator)
        {
            if (products == null || products.Count < 2)
            {
                return new AgroChemTankMixResult
                {
                    Status = "NOT_APPLICABLE",
                    Message = "Do kontroli mieszaniny potrzebne są co najmniej dwa preparaty."
                };
            }

            if (string.IsNullOrWhiteSpace(combinationEvidenceSource) || !evidenceReviewedByOperator)
            {
                return new AgroChemTankMixResult
                {
                    Status = "NOT_VERIFIED",
                    Message = "Brak zweryfikowanego źródła dotyczącego dokładnie tej kombinacji preparatów. Nie można potwierdzić zgodności mieszaniny.",
                    EvidenceSource = null
                };
            }

            return new AgroChemTankMixResult
            {
                Status = "EVIDENCE_RECORDED_REQUIRES_LABEL_CHECK",
                Message = "Zapisano źródło dotyczące kombinacji. Nadal sprawdź etykiety wszystkich preparatów, warunki mieszania, kolejność dodawania i ograniczenia.",
                EvidenceSource = combinationEvidenceSource.Trim()
            };
        }
    }
}
