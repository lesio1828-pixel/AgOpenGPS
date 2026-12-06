using System;
using System.Collections.Generic;

namespace AgOpenGPS
{
    /// <summary>
    /// Official Polish sources used by AgroChem. These are source landing pages,
    /// not a substitute for importing and parsing the current XLSX/label files.
    /// The application must retain the exact file, publication date and checksum
    /// for every imported dataset.
    /// </summary>
    public sealed class AgroChemDataSource
    {
        public string Name { get; private set; }
        public string Url { get; private set; }
        public string Purpose { get; private set; }
        public string UpdatePolicy { get; private set; }

        public AgroChemDataSource(string name, string url, string purpose, string updatePolicy)
        {
            Name = name;
            Url = url;
            Purpose = purpose;
            UpdatePolicy = updatePolicy;
        }
    }

    public static class AgroChemDataSources
    {
        public static IList<AgroChemDataSource> OfficialPolishSources
        {
            get
            {
                return new List<AgroChemDataSource>
                {
                    new AgroChemDataSource(
                        "MRiRW – Rejestr środków ochrony roślin",
                        "https://www.gov.pl/web/rolnictwo/rejestr-rodkow-ochrony-roslin",
                        "Status zezwoleń, terminy ważności, decyzje i wykaz preparatów.",
                        "MRiRW deklaruje aktualizację rejestru co trzy miesiące. Sprawdzaj datę pliku przed importem."),
                    new AgroChemDataSource(
                        "MRiRW – Wyszukiwarka zastosowań",
                        "https://www.gov.pl/web/rolnictwo/wyszukiwarka-srodkow-ochrony-roslin.",
                        "Powiązanie preparatu z uprawą, agrofagiem i konkretnym zastosowaniem.",
                        "Weryfikuj wynik z rejestrem i etykietą. Nie traktuj samej nazwy produktu jako zastosowania."),
                    new AgroChemDataSource(
                        "MRiRW – Etykiety, zezwolenia i decyzje",
                        "https://www.gov.pl/web/rolnictwo/etykiety-srodkow-ochrony-roslin",
                        "Wiążące warunki stosowania: dawki, terminy, BBCH, karencja, prewencja i ograniczenia.",
                        "Przed zatwierdzeniem zabiegu sprawdź najnowszą etykietę właściwą dla daty zabiegu.")
                };
            }
        }

        /// <summary>
        /// An import is usable only when its original file, publication date,
        /// retrieval time and checksum have been recorded. This class intentionally
        /// does not claim that a live connection or importer already exists.
        /// </summary>
        public static bool HasCompleteImportMetadata(
            string originalFileName,
            DateTime? publicationDate,
            DateTime? retrievedOn,
            string sha256)
        {
            return !string.IsNullOrWhiteSpace(originalFileName) &&
                   publicationDate.HasValue &&
                   retrievedOn.HasValue &&
                   !string.IsNullOrWhiteSpace(sha256) &&
                   sha256.Trim().Length == 64;
        }
    }
}
