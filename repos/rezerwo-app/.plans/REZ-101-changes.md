# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`. Pobierz strefę czasową biura (`offices.time_zone`) przez projekcję `RoomRow`. Wyznacz dla każdego biura granice tygodnia (poniedziałek 06:00 czasu lokalnego, źródło: OpenWiki `openwiki/week-policy.md`, sekcja `finance-week`), przelicz je strefą biura na UTC i porównaj z `starts_at_utc` (początek włącznie, koniec wyłącznie). Użyj `FinanceWeek.LocalDay` i `Bounds` (zwracają czas lokalny, nie UTC) z korektą dla poniedziałku przed 06:00, zob. `REZ-101.md`. Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj stałego zegara dla Warszawy i Lizbony. Sprawdź obie granice tygodnia, anulowane rezerwacje, liczniki zerowe i oba filtry sal.
