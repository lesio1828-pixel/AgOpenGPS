# AgroChem GPS

Modul ochrony roślin dla gałęzi `geoportal-6.8.6-clean` AgOpenGPS.

## Ustalenia sprzętowe

- Platforma: tablet Windows.
- AgOpenGPS: istniejąca wersja z integracją Geoportalu.
- Opryskiwacz: sterowanie ręczne.
- Regulacja dawki: ręczna.
- Szerokość robocza: 24 m.
- Moduł nie steruje zaworami, sekcjami ani dawką cieczy.

## Założenia integracji

1. Nie modyfikować istniejącego sterowania prowadzeniem i sekcjami.
2. Korzystać z granicy działki pobranej przez istniejącą integrację Geoportalu dopiero po jej zatwierdzeniu przez operatora.
3. Zapisywać plan i wykonanie zabiegu oddzielnie.
4. Rejestrować źródło, datę pobrania i wersję danych rejestracyjnych/etykiety.
5. Przy braku aktualnych danych wyświetlać „brak weryfikacji” — nigdy nie zakładać, że środek lub mieszanina są dozwolone.

## Zakres MVP

### Karta zabiegu

- działka i identyfikator działki;
- uprawa i odmiana (opcjonalnie);
- agrofag / cel zabiegu;
- data i godzina;
- faza BBCH;
- nazwy handlowe środków;
- dawki i jednostki;
- ilość wody na hektar;
- powierzchnia planowana i wykonana;
- uwagi operatora.

### Walidacja

Dla każdego produktu sprawdzać oddzielnie:

- czy zezwolenie jest ważne w dniu zabiegu;
- czy wskazana uprawa i agrofag są objęte zastosowaniem;
- minimalną i maksymalną dawkę oraz jednostkę;
- termin/fazę BBCH;
- maksymalną liczbę zabiegów i wymagany odstęp;
- okres karencji i prewencji;
- dodatkowe ograniczenia etykiety.

Mieszaniny zbiornikowe wolno oznaczyć jako „zweryfikowane” tylko wtedy, gdy istnieje wiarygodna podstawa dla konkretnej kombinacji. Dopuszczenie dwóch produktów osobno nie dowodzi zgodności ich mieszaniny. Jeśli brak potwierdzenia, wynik ma brzmieć „brak potwierdzenia zgodności — sprawdź etykiety”, a nie „dozwolone”.

### Ewidencja GPS

- Wykorzystać pozycję i geometrię pola dostępną w AgOpenGPS.
- Nie utożsamiać samego przejazdu ciągnika z opryskaną powierzchnią.
- Przy sterowaniu ręcznym operator musi potwierdzić początek/koniec zabiegu lub oznaczyć rzeczywisty stan sekcji.
- Szerokość 24 m jest ustawieniem roboczym; powierzchnia wymaga uwzględnienia pokrycia, zawracania, nakładek i wyłączonych fragmentów.
- Przed użyciem w dokumentacji prawnej porównać obliczenia z rzeczywistą ewidencją i wymaganiami obowiązującymi w dniu zabiegu.

## Proponowany podział kodu

- `Models`: karta zabiegu, produkt, zastosowanie, wynik walidacji.
- `Data`: lokalna baza SQLite i migracje.
- `Regulatory`: importer oficjalnych danych MRiRW oraz wersjonowanie źródeł.
- `Validation`: reguły dawki, uprawy, BBCH, liczby zabiegów, karencji i mieszanin.
- `AgOpenGps`: adapter odczytu pola, granicy i pozycji — bez sterowania maszyną.
- `UI`: formularze przyjazne obsłudze dotykowej.

## Kryteria bezpieczeństwa

- Każdy wynik walidacji pokazuje źródło i datę danych.
- Brak danych, niejednoznaczność lub nieaktualna etykieta skutkują statusem „niezweryfikowane”.
- Nie generować automatycznej rekomendacji zabiegu wyłącznie na podstawie nazwy handlowej.
- Operator zatwierdza zabieg; program nie zastępuje etykiety ani odpowiedzialności użytkownika.
- Dane ewidencji przechowywać lokalnie i umożliwić eksport/backup.

## Status

Ten plik dokumentuje zakres i zasady implementacji. Nie oznacza jeszcze, że walidator MRiRW, synchronizacja danych lub automatyczna ewidencja GPS są zaimplementowane albo przetestowane.
