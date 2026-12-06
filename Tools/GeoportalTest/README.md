# Geoportal WMS Test

Niezależna aplikacja diagnostyczna Windows Forms (.NET Framework 4.8) do sprawdzania standardowej ortofotomapy GUGiK w AgOpenGPS.

## Funkcje
- podgląd mapy z testowym providerem WMS EPSG:3857;
- przesuwanie mapy i zmiana powiększenia;
- ręczne wpisanie współrzędnych GPS;
- przycisk **TESTUJ WMS** wykonujący rzeczywiste żądanie GetMap dla kafla pod środkiem mapy;
- kontrola kodu HTTP, typu MIME oraz tego, czy odpowiedź da się odczytać jako obraz 256x256;
- szczegóły żądania i odpowiedzi w dolnym polu.

## Uruchomienie
W systemie Windows z .NET Framework 4.8 i .NET SDK:

```powershell
dotnet restore Tools/GeoportalTest/GeoportalTest.csproj
dotnet build Tools/GeoportalTest/GeoportalTest.csproj -c Release
```

Uruchom `Tools/GeoportalTest/bin/Release/net48/GeoportalTest.exe`.

Domyślny punkt mapy to Warszawa. Wpisz współrzędne swojego pola albo przesuń mapę. Kliknij **TESTUJ WMS**. Poprawny test powinien pokazać HTTP 200 oraz obraz 256x256. Sama odpowiedź HTTP 200 bez poprawnego obrazu nie jest zaliczana jako sukces.

Aplikacja jest narzędziem testowym i nie zmienia konfiguracji ani sterowania AgOpenGPS.
