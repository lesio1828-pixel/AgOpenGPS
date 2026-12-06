# AgroChem GPS – format importu danych etykiet

Importer `AgroChemCsvImporter` przyjmuje UTF-8 CSV z separatorem średnikowym. To **format pośredni po sprawdzeniu i przepisaniu danych** z oficjalnych materiałów MRiRW, a nie bezpośredni parser plików XLSX ani etykiet PDF/DOCX.

## Kolumny

Nagłówki muszą być dokładnie zgodne (wielkość liter nie ma znaczenia):

```csv
AuthorizationNumber;ProductName;Crop;Target;DoseUnit;MinimumDose;MaximumDose;AuthorizationValidFrom;AuthorizationValidTo;MinimumBbch;MaximumBbch;MaximumApplications;MinimumIntervalDays;PreHarvestIntervalDays;SourceTitle;SourceUrl;SourceRetrievedOn;LabelVersion
```

- Daty: `YYYY-MM-DD` (akceptowany jest też `DD.MM.YYYY`).
- Dawki: liczby dziesiętne; polski przecinek jest akceptowany, np. `0,25`.
- Jednostka dawki musi być jednoznaczna i zgodna z etykietą (np. `l/ha`, `kg/ha`).
- Każdy rekord musi mieć numer zezwolenia, preparat, uprawę, cel/agrofag, zakres dawki, ważność zezwolenia, zakres BBCH, limit zabiegów, odstęp, karencję i dane źródła.
- `SourceUrl` musi wskazywać pełny adres HTTP/HTTPS; `SourceTitle`, `SourceRetrievedOn` i `LabelVersion` są obowiązkowe.
- Puste lub niejednoznaczne wartości nie są uzupełniane automatycznie. Rekord z błędem trafia do listy błędów, nie do listy poprawnych rekordów.

## Ważne ograniczenie źródeł MRiRW

MRiRW publikuje oddzielnie rejestr zezwoleń, wyszukiwarkę zastosowań oraz etykiety. Wyszukiwarka zawiera m.in. tekstowe opisy dawek i terminów, które mogą obejmować kilka wariantów lub warunków BBCH. Nie wolno mechanicznie zamieniać takiego tekstu na jedną dawkę lub jeden zakres bez interpretacji etykiety. Dlatego importer wymaga już znormalizowanych, sprawdzonych danych i nie twierdzi, że samodzielnie odczytał oryginalny arkusz MRiRW.

Źródła do ręcznej weryfikacji:
- Rejestr: https://www.gov.pl/web/rolnictwo/rejestr-rodkow-ochrony-roslin
- Wyszukiwarka zastosowań: https://www.gov.pl/web/rolnictwo/wyszukiwarka-srodkow-ochrony-roslin---zastosowanie
- Etykiety i decyzje: https://www.gov.pl/web/rolnictwo/etykiety-srodkow-ochrony-roslin

Importer nie zapisuje sam danych do bazy aplikacji i nie aktywuje automatycznej kontroli zabiegu. Najpierw należy przejrzeć `AgroChemCsvImportResult.Errors` i dopiero potem przekazać poprawne rekordy do warstwy magazynowania. Brak danych nie oznacza dopuszczenia środka.
