# REZ-101: Tygodniowa liczba rezerwacji sal

Status: plan zweryfikowany z kodem; implementacja dopiero po wyraźnym „implement".

`GET /rooms` zwraca dla każdej aktywnej sali pole `weekly_booking_count` (liczba całkowita).
Sala bez pasujących rezerwacji ma zero. Filtry `officeId` i `equipment` (bez rozróżniania wielkości liter) działają jak dotąd.
Poza zakresem: `AdminRoomsController`, `GET /rooms/{id}/availability`, inne trasy, UI, wykresy, eksporty.

## Reguła tygodnia

Źródło: OpenWiki MCP, wiki `workshop`, `openwiki/week-policy.md`, sekcja `finance-week` (odczytane w tej sesji):
tydzień biura zaczyna się w poniedziałek o 06:00 czasu lokalnego biura i kończy tuż przed 06:00 następnego poniedziałku; strefa każdego biura; liczone potwierdzone rezerwacje po czasie startu.

Przedział: `starts_at_utc >= start AND starts_at_utc < end` (początek włącznie, koniec wyłącznie), granice liczone osobno dla każdego biura i przeliczone na UTC.

## Stan kodu (zweryfikowany)

| Fakt | Metoda |
| --- | --- |
| `RoomsController(Db db)` nie ma `TimeProvider`; `TimeProvider` jest singletonem w `Program.cs:10`, a `ApiFactory` podmienia go na `FakeTimeProvider` (`ApiFactory.cs:26-27`) | odczytane w kodzie |
| `RoomRow` to `file sealed record` w `RoomsController.cs:78` (bez `time_zone`); zapytanie nie łączy `offices` | LSP (`csharp-definition`, definicja `RoomRow`) + odczyt |
| `Room` (`RoomModels.cs:3`) nie ma pola licznika; jedyne miejsce tworzące `Room` to `RoomsController.List` (`:35`); `AdminRoomsController` zwraca `new { id }` | odczyt + grep po `Room(` w `src` |
| `FinanceWeek` (`lib/Rezerwo.Finance.Weeks.dll`, tylko zdekompilowany): `DateOnly LocalDay(DateTimeOffset, TimeZoneInfo)`, `DateTimeOffset FollowingMidnightUtc(DateOnly, TimeZoneInfo)`, `(DateTime, DateTime) Bounds(DateOnly, TimeZoneInfo)` | LSP dla `LocalDay` i `FollowingMidnightUtc`; `Bounds` przez refleksję w kontenerze `dotnet` (LSP nie ma jego użycia w kodzie) |
| `Bounds(data)` zwraca czas lokalny `Kind=Unspecified`; `Bounds(2026-11-30)` → `[2026-11-30 06:00, 2026-12-07 06:00)`, `Bounds(2026-11-29)` (niedziela) → `[2026-11-23 06:00, 2026-11-30 06:00)`; ten sam wynik dla Warszawy i Lizbony | uruchomione w kontenerze |
| `LocalDay(2026-11-30T05:30Z)` daje `2026-11-30` (poniedziałek) zarówno dla Warszawy (06:30 lokalnie), jak i Lizbony (05:30 lokalnie): zwraca dobę kalendarzową, nie uwzględnia 06:00 | uruchomione w kontenerze |
| `FakeTimeProvider.AdjustTime` cofa zegar (Microsoft.Extensions.TimeProvider.Testing 9.10.0, wersja z `Rezerwo.Api.Tests.csproj`); `SetUtcNow` wstecz rzuca `ArgumentOutOfRangeException` | uruchomione w kontenerze |
| W kodzie występują tylko statusy `confirmed` i `cancelled`; schemat nie ogranicza wartości | grep (`BookingService`, `BillingService`, seed) + `001_init.up.sql` |
| `starts_at_utc` to `TEXT`; istniejące zapytania i seed używają parametrów `DateTime` w UTC | odczyt; zachowanie na granicy co do sekundy: wnioskowane, potwierdzi test |

### Pułapka: `OccupancyWindow`

`Rooms/OccupancyWindow.ForOffice` liczy tydzień od poniedziałku 00:00 czasu lokalnego, nie od 06:00. Nie używać go do tej funkcji; ma własny test (`OccupancyWindowTests`), którego nie ruszamy.

## Kroki implementacji

1. `RoomsController`: dodać `TimeProvider time` do konstruktora.
2. Rozszerzyć zapytanie o `JOIN offices o ON o.id=rooms.office_id` i `RoomRow` o `time_zone`. Zachować `is_active=1` i filtr `officeId`.
3. Dla każdego biura (po `time_zone`) policzyć granice:
   - `now = time.GetUtcNow()`, `localNow = TimeZoneInfo.ConvertTime(now, zone)`, `day = FinanceWeek.LocalDay(now, zone)`;
   - jeśli `day.DayOfWeek == Monday` i `localNow.TimeOfDay < 06:00`, to `day = day.AddDays(-1)` (korekta, bo `LocalDay` ignoruje 06:00);
   - `(s, e) = FinanceWeek.Bounds(day, zone)`; `startUtc = TimeZoneInfo.ConvertTimeToUtc(s, zone)`, `endUtc = TimeZoneInfo.ConvertTimeToUtc(e, zone)`. Nie porównywać `s`/`e` bezpośrednio z `starts_at_utc`.
4. Policzyć `COUNT(*)` rezerwacji `status='confirmed'` z `starts_at_utc >= @start AND starts_at_utc < @end` per sala, z parametrami `DateTime` UTC (konwencja jak w `Availability`). Sale bez rezerwacji dostają 0.
5. Dodać `int weekly_booking_count` do `Room` (`RoomModels.cs`) i przekazać w `new Room(...)` w `List`. Nazwa w JSON zostaje `weekly_booking_count`: pozostałe pola `Room` są snake_case, a rekord jest serializowany bez zmian.
6. Nie ruszać `Availability`, `AdminRoomsController`, `Billing`.

## Testy (`Rezerwo.Api.Tests`)

Dane seedowane przy starcie hosta zawierają rezerwacje względem zegara z chwili startu (`2026-12-01T09:00Z`): 20 potwierdzonych w pokojach 1-5 (po 4 na pokój) w dniach 2-6 grudnia, 56 historycznych w listopadzie (pokoje 1-4, rezerwacje z listopada 1-14, nie wchodzą w testowane tygodnie) i 4 dla nieaktywnej Bzury (6). Wszystkie rezerwacje seedowe należą do Warszawy; Lizbona (pokoje 7-9) nie ma żadnych.

- Zegar ustawić dopiero po utworzeniu klienta (`CreateClient()`), żeby nie przesunąć seedu: `app.Clock.AdjustTime(2026-11-30T05:30:00Z)`.
- Rezerwacje graniczne wstawić bezpośrednio SQL-em (`app.Services.GetRequiredService<Db>().Open()`): `POST /bookings` odrzuca godziny poza 08:00-20:00 lokalnie (`outside_office_hours`) i starty bliższe niż 30 min od teraz, więc granic 06:00 nie da się nim wstawić.
- O `2026-11-30T05:30Z`: Warszawa (06:30 lokalnie, UTC+1) jest w tygodniu `[2026-11-30T05:00Z, 2026-12-07T05:00Z)`; Lizbona (05:30 lokalnie, UTC+0, poniedziałek przed 06:00) jeszcze w `[2026-11-23T06:00Z, 2026-11-30T06:00Z)`. To jednocześnie test korekty z kroku 3.
- Granice: Warszawa `2026-11-30T05:00Z` (liczona), `2026-11-30T04:59Z` (nie), `2026-12-07T05:00Z` (nie); Lizbona `2026-11-23T06:00Z` (liczona), `2026-11-23T05:59Z` (nie), `2026-11-30T06:00Z` (nie).
- Oczekiwane liczniki Warszawy = 4 z seedu (pokoje 1-5) + dodane rezerwacje; asercje na konkretnych id sal i wartościach.
- Anulowana nie jest liczona; sala bez rezerwacji jest na liście z `0`; rezerwacja zaczęta przed tygodniem i nachodząca na niego nie jest liczona.
- Filtry `officeId` i `equipment` (np. `TABLICA` vs `tablica`) nadal działają; tylko `GET /rooms` ma nowe pole (odpowiedź `availability` bez zmian).
- Odpowiedź czytać jako `JsonElement`, bez nowego typu w testach.

## Otwarte

- Zachowanie `Bounds` dla dat w środku tygodnia (nie tylko niedziela i poniedziałek) nie było mierzone; krok 3 używa go tylko dla poniedziałku lub niedzieli, więc nie wpływa na plan.
- Zachowanie na przejściu czasu letniego/zimowego (poniedziałek 06:00 w tygodniu zmiany czasu) niezmierzone; `ConvertTimeToUtc` obsługuje to per strefa, ale dodać przypadek do testu, jeśli zakres pozwoli.
