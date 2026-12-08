using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AgOpenGPS
{
    /// <summary>
    /// Data contract for a single, sourced label use. Populate only from a
    /// verified, current MRiRW authorization/label import. Empty data must never
    /// be interpreted as permission to use a product.
    /// </summary>
    public sealed class AgroChemLabelUse
    {
        public string AuthorizationNumber { get; set; }
        public string ProductName { get; set; }
        public string Crop { get; set; }
        public string Target { get; set; }
        public string DoseUnit { get; set; }
        public decimal? MinimumDose { get; set; }
        public decimal? MaximumDose { get; set; }
        public DateTime? AuthorizationValidFrom { get; set; }
        public DateTime? AuthorizationValidTo { get; set; }
        public int? MinimumBbch { get; set; }
        public int? MaximumBbch { get; set; }
        public int? MaximumApplications { get; set; }
        public int? MinimumIntervalDays { get; set; }
        public int? PreHarvestIntervalDays { get; set; }
        public string SourceTitle { get; set; }
        public string SourceUrl { get; set; }
        public DateTime? SourceRetrievedOn { get; set; }
        public string LabelVersion { get; set; }
    }

    public sealed class AgroChemValidationRequest
    {
        public string ProductName { get; set; }
        public string Crop { get; set; }
        public string Target { get; set; }
        public string DoseUnit { get; set; }
        public decimal DosePerHa { get; set; }
        public DateTime ApplicationDate { get; set; }
        public int? Bbch { get; set; }
        public DateTime? PlannedHarvestDate { get; set; }
        public IList<DateTime> PreviousApplications { get; set; }

        public AgroChemValidationRequest()
        {
            PreviousApplications = new List<DateTime>();
        }
    }

    public sealed class AgroChemValidationIssue
    {
        public string Code { get; private set; }
        public string Message { get; private set; }
        public bool IsBlocking { get; private set; }

        public AgroChemValidationIssue(string code, string message, bool isBlocking)
        {
            Code = code;
            Message = message;
            IsBlocking = isBlocking;
        }
    }

    public sealed class AgroChemValidationResult
    {
        public string Status { get; internal set; }
        public IList<AgroChemValidationIssue> Issues { get; private set; }
        public string SourceTitle { get; internal set; }
        public string SourceUrl { get; internal set; }
        public DateTime? SourceRetrievedOn { get; internal set; }
        public string LabelVersion { get; internal set; }

        public AgroChemValidationResult()
        {
            Status = "NOT_VERIFIED";
            Issues = new List<AgroChemValidationIssue>();
        }
    }

    /// <summary>
    /// Conservative label-rule evaluator. It does not infer tank-mix
    /// compatibility and does not recommend products. Missing label fields
    /// produce NOT_VERIFIED warnings, never an approval.
    /// </summary>
    public static class AgroChemLabelValidator
    {
        public static IList<DateTime> FindPreviousApplications(
            IEnumerable<AgroChemRecord> records,
            string fieldName,
            string crop,
            string productName,
            DateTime applicationDate)
        {
            return (records ?? Enumerable.Empty<AgroChemRecord>())
                .Where(record => record != null &&
                    record.DateLocal.Date <= applicationDate.Date &&
                    string.Equals(record.FieldName ?? "", fieldName ?? "", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(record.Crop ?? "", crop ?? "", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(record.Product ?? "", productName ?? "", StringComparison.OrdinalIgnoreCase))
                .Select(record => record.DateLocal.Date)
                .OrderBy(date => date)
                .ToList();
        }

        public static AgroChemValidationResult Validate(
            AgroChemValidationRequest request,
            AgroChemLabelUse use)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            var result = new AgroChemValidationResult();
            if (use == null)
            {
                Add(result, "LABEL_NOT_FOUND",
                    "Brak dokładnego rekordu zastosowania w bazie etykiet. Nie potwierdzono dopuszczenia.", true);
                return result;
            }

            result.SourceTitle = use.SourceTitle;
            result.SourceUrl = use.SourceUrl;
            result.SourceRetrievedOn = use.SourceRetrievedOn;
            result.LabelVersion = use.LabelVersion;

            if (string.IsNullOrWhiteSpace(use.AuthorizationNumber) ||
                string.IsNullOrWhiteSpace(use.SourceTitle) ||
                string.IsNullOrWhiteSpace(use.SourceUrl) ||
                !use.SourceRetrievedOn.HasValue ||
                string.IsNullOrWhiteSpace(use.LabelVersion))
            {
                Add(result, "SOURCE_INCOMPLETE",
                    "Rekord nie ma pełnych danych źródłowych, daty pobrania lub wersji etykiety.", true);
            }

            if (!Same(request.ProductName, use.ProductName))
                Add(result, "PRODUCT_MISMATCH", "Nazwa preparatu nie odpowiada rekordowi etykiety.", true);
            if (!Same(request.Crop, use.Crop))
                Add(result, "CROP_NOT_MATCHED", "Uprawa nie odpowiada dokładnemu zastosowaniu w etykiecie.", true);
            if (!Same(request.Target, use.Target))
                Add(result, "TARGET_NOT_MATCHED", "Agrofag/cel nie odpowiada dokładnemu zastosowaniu w etykiecie.", true);

            DateTime day = request.ApplicationDate.Date;
            if (!use.AuthorizationValidFrom.HasValue || !use.AuthorizationValidTo.HasValue)
                Add(result, "AUTHORIZATION_DATES_MISSING", "Brak dat ważności zezwolenia — nie można potwierdzić terminu.", true);
            else if (day < use.AuthorizationValidFrom.Value.Date || day > use.AuthorizationValidTo.Value.Date)
                Add(result, "AUTHORIZATION_OUT_OF_DATE", "Data zabiegu jest poza okresem ważności zezwolenia.", true);

            if (!use.MinimumDose.HasValue || !use.MaximumDose.HasValue ||
                string.IsNullOrWhiteSpace(use.DoseUnit))
                Add(result, "DOSE_RULE_MISSING", "Brak kompletnego zakresu dawki lub jednostki w etykiecie.", true);
            else
            {
                if (!Same(request.DoseUnit, use.DoseUnit))
                    Add(result, "DOSE_UNIT_MISMATCH", "Jednostka dawki różni się od jednostki podanej w etykiecie.", true);
                if (request.DosePerHa < use.MinimumDose.Value || request.DosePerHa > use.MaximumDose.Value)
                    Add(result, "DOSE_OUT_OF_RANGE",
                        string.Format(CultureInfo.InvariantCulture,
                            "Dawka {0} jest poza zakresem etykiety {1}–{2} {3}/ha.",
                            request.DosePerHa, use.MinimumDose.Value, use.MaximumDose.Value, use.DoseUnit), true);
            }

            if (!use.MinimumBbch.HasValue || !use.MaximumBbch.HasValue)
                Add(result, "BBCH_RULE_MISSING", "Brak kompletnego zakresu BBCH — termin niezweryfikowany.", true);
            else if (!request.Bbch.HasValue)
                Add(result, "BBCH_NOT_ENTERED", "Nie podano fazy BBCH.", true);
            else if (request.Bbch.Value < use.MinimumBbch.Value || request.Bbch.Value > use.MaximumBbch.Value)
                Add(result, "BBCH_OUT_OF_RANGE", "Podana faza BBCH jest poza zakresem etykiety.", true);

            IList<DateTime> previous = request.PreviousApplications ?? new List<DateTime>();
            if (!use.MaximumApplications.HasValue)
                Add(result, "APPLICATION_LIMIT_MISSING", "Brak limitu liczby zabiegów w danych etykiety.", true);
            else if (previous.Count + 1 > use.MaximumApplications.Value)
                Add(result, "APPLICATION_LIMIT_EXCEEDED", "Przekroczono maksymalną liczbę zabiegów.", true);

            if (!use.MinimumIntervalDays.HasValue && previous.Count > 0)
                Add(result, "INTERVAL_RULE_MISSING", "Brak danych o minimalnym odstępie między zabiegami.", true);
            else if (use.MinimumIntervalDays.HasValue && previous.Count > 0)
            {
                DateTime last = previous.Max(x => x.Date);
                if (day < last.AddDays(use.MinimumIntervalDays.Value))
                    Add(result, "INTERVAL_TOO_SHORT", "Nie zachowano minimalnego odstępu między zabiegami.", true);
            }

            if (request.PlannedHarvestDate.HasValue)
            {
                if (!use.PreHarvestIntervalDays.HasValue)
                    Add(result, "PHI_RULE_MISSING", "Brak okresu karencji w danych etykiety.", true);
                else if (request.PlannedHarvestDate.Value.Date < day.AddDays(use.PreHarvestIntervalDays.Value))
                    Add(result, "PHI_NOT_MET", "Planowany zbiór przypada przed upływem okresu karencji.", true);
            }
            else
            {
                Add(result, "HARVEST_DATE_NOT_SET", "Nie podano planowanej daty zbioru; karencja nie została oceniona.", false);
            }

            result.Status = result.Issues.Any(x => x.IsBlocking) ? "NOT_VERIFIED" : "CHECKED_WITH_WARNINGS";
            if (!result.Issues.Any())
                result.Status = "RULES_MATCH_LABEL_DATA";

            return result;
        }

        private static bool Same(string left, string right)
        {
            return !string.IsNullOrWhiteSpace(left) &&
                !string.IsNullOrWhiteSpace(right) &&
                string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static void Add(AgroChemValidationResult result, string code, string message, bool blocking)
        {
            result.Issues.Add(new AgroChemValidationIssue(code, message, blocking));
        }
    }
}
