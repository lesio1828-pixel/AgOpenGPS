# AgroChem GPS – MVP

This module is the first in-application step toward a crop-protection workflow integrated with AgOpenGPS.

## Current MVP

- Opens from the AgOpenGPS **Field Tools** menu.
- Reads the active field name and current GPS position from the existing FormGPS model.
- Uses the configured 24 m sprayer boom width.
- Calculates total product quantity and carrier-water volume from entered hectares and per-hectare rates.
- Saves records locally to `%LOCALAPPDATA%\\AgOpenGPS\\AgroChem\\spray-records.xml`.
- Exports the complete treatment history to UTF-8 CSV (semicolon-delimited, Excel-friendly), including treatment data, GPS summary, measurement method, and label-verification status. Text cells are escaped and guarded against spreadsheet-formula injection.
- Exports a native XLSX workbook with separate `Zabiegi`, `Dawki i ilosci`, and `GPS` worksheets. GPS rows are explicitly identified as vehicle-track observations, not proof of liquid flow or sprayed coverage.
- Stores the field name, timestamp, crop, product, entered area, dose, water rate, calculated quantities, boom width, GPS track distance, effective working width, area-measurement method, and timestamped GPS track points.

## MRiRW use-search import

The form supports direct import of the official MRiRW XLSX workbook and the semicolon-delimited CSV export. The XLSX importer locates a worksheet by the complete set of 18 official column names (including `nazwa`, `NrZezw`, `uprawa`, `agrofag`, `dawka`, `termin`, and the remaining official fields). It reads shared strings and inline strings, preserves multiline text, and converts Excel 1900-date-system serial values in the three authorization/sale/use date columns. It does not infer missing data or silently map unknown column names.

The local reference catalogue is stored in `%LOCALAPPDATA%\\AgOpenGPS\\AgroChem\\mrirw-use-search.xml`; the previous local set is copied into the `archive` subfolder before replacement. Search is available by product, crop, and target. These records are from the MRiRW use-search dataset, not complete product labels, and must not by themselves approve a treatment. The XLSX importer requires the expected official 18-column schema; if MRiRW changes it, import is rejected until the mapping is reviewed.

Official source: https://www.gov.pl/web/rolnictwo/wyszukiwarka-srodkow-ochrony-roslin---zastosowanie (source update shown by MRiRW: 01.12.2026).

## GPS track capture

- Turning AgOpenGPS Autosteer on starts track capture when a valid GPS position and a valid effective working width (greater than 0 m and no more than 24 m) are available.
- If GPS is not ready when Autosteer is enabled, the form retries the start check once per second until a valid fix is available or Autosteer is turned off.
- Turning Autosteer off ends the current track capture. A GPS outage or implausible position jump starts a new track segment instead of connecting unrelated points.
- The operator can also start, pause, resume, and finish a track manually.
- Saving a treatment is blocked while track capture is active or paused; finish the measurement first.
- The displayed area derived from GPS is an estimate: accepted track distance multiplied by the entered effective working width. It does not account for manual section switching, overlap, headlands, skipped areas, or actual spray flow.
- Treatment history can display a separate orange-red diagnostic map layer for potential overlaps between long, near-parallel GPS track segments. The `Pokaż możliwe nakładki` checkbox toggles this layer; the blue route remains the recorded vehicle track. Highlighted fragments are clipped to the estimated shared longitudinal span and are not proof of sprayed coverage or liquid flow. The detector is heuristic and its pair count is not a count of unique field locations.
- The treatment history labels this value `GPS_TRACK_ESTIMATE`; manually edited area is stored as `MANUAL_ENTRY`. Editing the area after GPS calculation changes its source to manual entry.
- `GPS_TRACK_ESTIMATE` must not be interpreted as net treated area. Repeated passes are counted again, and the estimate can therefore exceed the actual field coverage. The effective width is an operator-entered value, not a sensor measurement of the liquid spray pattern.

## Safety boundary

The MVP does **not** contain the current Polish MRiRW register or approved product labels. Every saved entry is marked `NOT_VERIFIED`. The form explicitly warns that its arithmetic is not an approval to apply a pesticide. It does not recommend products, approve tank mixes, or command sprayer valves or rate controllers.

Do not use this MVP as a substitute for checking the current product label and official authorization.

## Next implementation stages

1. Import and version the current MRiRW product register and label documents.
2. Build a rules engine for crop, target pest, BBCH, dose range, maximum number of applications, intervals, buffer zones, and pre-harvest interval.
3. Add a tank-mix compatibility workflow. Unknown combinations must remain unverified; separate product authorizations do not imply tank-mix compatibility.
4. Improve the GPS record only after defining a trustworthy application-state source. AgOpenGPS exposes logical section states and section output states, but these do not independently prove that a manually operated sprayer valve is open or that liquid is flowing. The current GPS track is a vehicle path, not proof of sprayed coverage. A coverage map must remain an estimate unless actual section/flow feedback is available and validated.
5. Extend the treatment-history export with a native XLSX workbook and add an audit trail for record changes.
6. Validate the integration against the tablet build before field use.

## Design constraints

- Keep AgOpenGPS steering, section control, and rate-controller outputs unchanged.
- Keep the AgroChem feature optional and reachable from Field Tools.
- Prefer local/offline operation in the field.
- Show the source and effective date of every pesticide rule.
- Fail closed: missing, stale, or ambiguous label data must never be shown as an approved use.
