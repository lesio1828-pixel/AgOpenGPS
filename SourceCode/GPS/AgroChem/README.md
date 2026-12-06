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

The form can import the semicolon-delimited CSV export from the official MRiRW use-search page into `%LOCALAPPDATA%\\AgOpenGPS\\AgroChem\\mrirw-use-search.xml`. The previous local export is copied into the `archive` subfolder before replacement. Search is available by product, crop, and target. This dataset contains reference fields (including dose and timing text), but it does not contain every detailed label restriction in a normalized form. It must not be used by itself to approve a treatment. The XLSX source is not yet imported directly; export/download it as CSV first.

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
