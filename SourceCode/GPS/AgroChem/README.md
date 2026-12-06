# AgroChem GPS – MVP

This module is the first in-application step toward a crop-protection workflow integrated with AgOpenGPS.

## Current MVP

- Opens from the AgOpenGPS **Field Tools** menu.
- Reads the active field name and current GPS position from the existing FormGPS model.
- Uses the configured 24 m sprayer boom width.
- Calculates total product quantity and carrier-water volume from entered hectares and per-hectare rates.
- Saves records locally to `%LOCALAPPDATA%\\AgOpenGPS\\AgroChem\\spray-records.xml`.
- Stores the field name, timestamp, crop, product, entered area, dose, water rate, calculated quantities, boom width, and GPS position at the time of saving.

## MRiRW use-search import

The form supports direct import of the official MRiRW XLSX workbook and the semicolon-delimited CSV export. The XLSX importer locates a worksheet by the complete set of 18 official column names (including `nazwa`, `NrZezw`, `uprawa`, `agrofag`, `dawka`, `termin`, and the remaining official fields). It reads shared strings and inline strings, preserves multiline text, and converts Excel 1900-date-system serial values in the three authorization/sale/use date columns. It does not infer missing data or silently map unknown column names.

The local reference catalogue is stored in `%LOCALAPPDATA%\\AgOpenGPS\\AgroChem\\mrirw-use-search.xml`; the previous local set is copied into the `archive` subfolder before replacement. Search is available by product, crop, and target. These records are from the MRiRW use-search dataset, not complete product labels, and must not by themselves approve a treatment. The XLSX importer requires the expected official 18-column schema; if MRiRW changes it, import is rejected until the mapping is reviewed.

Official source: https://www.gov.pl/web/rolnictwo/wyszukiwarka-srodkow-ochrony-roslin---zastosowanie (source update shown by MRiRW: 01.12.2026).

## Safety boundary

The MVP does **not** contain the current Polish MRiRW register or approved product labels. Every saved entry is marked `NOT_VERIFIED`. The form explicitly warns that its arithmetic is not an approval to apply a pesticide. It does not recommend products, approve tank mixes, or command sprayer valves or rate controllers.

Do not use this MVP as a substitute for checking the current product label and official authorization.

## Next implementation stages

1. Import and version the current MRiRW product register and label documents.
2. Build a rules engine for crop, target pest, BBCH, dose range, maximum number of applications, intervals, buffer zones, and pre-harvest interval.
3. Add a tank-mix compatibility workflow. Unknown combinations must remain unverified; separate product authorizations do not imply tank-mix compatibility.
4. Read actual field boundary and coverage/application data from AgOpenGPS. The current MVP only records the current field name and a GPS point; it does not claim to measure sprayed area automatically.
5. Add treatment history, offline database updates, export, and audit trail.
6. Validate the integration against the tablet build before field use.

## Design constraints

- Keep AgOpenGPS steering, section control, and rate-controller outputs unchanged.
- Keep the AgroChem feature optional and reachable from Field Tools.
- Prefer local/offline operation in the field.
- Show the source and effective date of every pesticide rule.
- Fail closed: missing, stale, or ambiguous label data must never be shown as an approved use.
