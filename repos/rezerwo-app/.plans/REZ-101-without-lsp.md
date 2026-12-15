# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana z kodem, bez LSP)

Status: szkic zweryfikowany z kodem; implementacja po wyraźnym „implement".

Ten plan powstał z odczytu kodu (`RoomsController`, `Program`, `Db`, `SqliteExtensions`, `ApiFactory`, testy API, testy `rezerwo-e2e`, `web/packages/api-client`) i z reguły z OpenWiki. Nie użyto LSP (`csharp-definition`). Oryginał `REZ-101.md` zostaje bez zmian. Przy każdym twierdzeniu o kodzie jest wskazany dowód (plik:linia albo pomiar).

## Zakres

Zwracaj `weekly_booking_count` (liczba całkowita) dla każdej sali z `GET /rooms`, w istniejącym typie `Room`.
Aktywne sale bez pasujących rezerwacji zostają na liście z zerem. Filtry `officeId` i `equipment` (ten drugi bez rozróżniania wielkości liter) działają jak dziś.
Poza zakresem: odpowiedzi administracyjne, dostępność, inne trasy, UI, wykresy, eksporty, inne tygodnie.

## Reguła tygodnia

Źródło: OpenWiki MCP, wiki `workshop`, strona `openwiki/week-policy.md`, sekcja `finance-week`.

- Początek: poniedziałek 06:00 czasu lokalnego biura, należy do zakresu.
- Koniec: następny poniedziałek 06:00 czasu lokalnego, nie należy do zakresu.
- Strefa: `offices.time_zone` każdego biura. Liczą się rezerwacje `confirmed`, po czasie startu.
- Ticket mówi „bieżący tydzień" bez definicji; potwierdzone przez użytkownika, że chodzi o tydzień finansowy z wiki.

## Weryfikacja kroków z `REZ-101.md` względem kodu

| Krok z oryginału | Werdykt | Dowód i uwaga |
|---|---|---|
| 1. Czas z `TimeProvider` | Poprawny | `Program.cs:10` rejestruje singleton `TimeProvider`; `ApiFactory.cs:26-27` podmienia go na `Clock`. Kontroler ma dziś konstruktor `RoomsController(Db db)` (`RoomsController.cs:10`), trzeba dodać `TimeProvider time`. |
| 2. `FinanceWeek.LocalDay(now, zone)` „zwraca UTC `DateTime`" | Niepoprawny w oryginale | Kod pokazuje tylko użycie: `LocalDay(DateTimeOffset, zone)` daje wartość przekazywaną do `FollowingMidnightUtc(day, zone)`, którego wynik ma `.UtcDateTime` (`RoomsController.cs:61-63`). To nazwa „LocalDay", nie „chwila UTC". Dalsze szczegóły: sekcja „Co wiadomo o `FinanceWeek`". |
| 3. „Użyj granic bez dodatkowego przeliczania strefy" | Niepoprawny | Reguła tygodnia jest w czasie lokalnym biura, a `starts_at_utc` jest w UTC (`AGENTS.md` API: „timestamps UTC"; `001_init.up.sql`: kolumna `TEXT`). Granice trzeba przeliczyć na UTC strefą biura. |
| 4. Zlicz potwierdzone rezerwacje po `starts_at_utc` | Poprawny | Wartości `status` w kodzie: `confirmed`, `cancelled` (`BookingService.cs:47,62,172`, `BillingService.cs:71,101`). Schemat nie ogranicza wartości. |
| 5. Aktywne sale bez rezerwacji → 0 | Poprawny | `List` już filtruje `is_active=1` (`RoomsController.cs:21`); zero daje brak wpisu w słowniku liczników. |
| 6. Mapowanie na `Room` w `List` | Poprawny, z uzupełnieniem | `Room` jest używany tylko w `RoomsController.List` (grep `Room\b` w `src`); `AdminRoomsController` zwraca własne obiekty, więc nowe pole nie wycieknie na inne trasy. Pole dodajemy na końcu rekordu `Room`. |

## Kroki implementacji

1. **`RoomsController`: dodaj `TimeProvider time`** do konstruktora głównego.
2. **Strefy biur bez ruszania istniejącego SELECT-a.** Oryginał (`REZ-101-changes.md`) każe rozszerzyć `RoomRow` o strefę przez projekcję. Dziś zapytanie czyta `FROM rooms` z niekwalifikowanymi kolumnami `id,office_id,name,...` (`RoomsController.cs:20`). Po `JOIN offices` kolumny `id` i `name` stają się niejednoznaczne (`offices` też je ma, `001_init.up.sql:1`), więc trzeba by kwalifikować każdą kolumnę. Prostsza opcja: osobne zapytanie `SELECT id,time_zone FROM offices` do słownika `officeId → TimeZoneInfo`. `RoomRow` i istniejący SELECT bez zmian. Plan zakłada tę opcję.
3. **Granice tygodnia per biuro** (`start`, `end` jako `DateTime` UTC), na bazie `time.GetUtcNow()`:
   - `local = TimeZoneInfo.ConvertTime(now, zone)`;
   - `monday6 = local.Date.AddDays(-((int)local.DayOfWeek + 6) % 7).AddHours(6)` (lokalny poniedziałek 06:00 tygodnia, w którym leży `local`);
   - jeśli `local.DateTime < monday6`, to `monday6 = monday6.AddDays(-7)` (poniedziałek przed 06:00 należy jeszcze do poprzedniego tygodnia);
   - `start = ConvertTimeToUtc(monday6, zone)`, `end = ConvertTimeToUtc(monday6.AddDays(7), zone)`. `AddDays` na czasie lokalnym, a nie `+168 h`, bo tydzień ze zmianą czasu ma 167 albo 169 godzin. Godzina 06:00 nie wpada w lukę zmiany czasu w strefach `Europe/Warsaw` i `Europe/Lisbon` (przestawienia o 01:00-03:00), więc `ConvertTimeToUtc` jej nie odrzuci. To rozumowanie, nie pomiar.
   - Ta wersja używa wyłącznie BCL i nie zależy od niezweryfikowanego zachowania biblioteki `FinanceWeek`. `FinanceWeek.Bounds` jest opcją po potwierdzeniu (zob. niżej).
4. **Zliczanie**: dla każdego biura jedno zapytanie grupujące, np.
   `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end AND room_id IN (SELECT id FROM rooms WHERE office_id=@officeId) GROUP BY room_id`
   z parametrami `DateTime` w UTC. `COUNT(*)` wraca jako `long`, rzutuj na `int`. Konwencja parametrów `DateTime` UTC jest taka sama jak w `Availability` i `BookingService.cs:47-53`; seed zapisuje `DateTime` tym samym providerem (`SqliteExtensions.cs`, `InsertBooking`).
5. **Mapowanie**: do `Room` dodaj `int weekly_booking_count` na końcu; w `List` podaj `counts.GetValueOrDefault(roomId)`. Liczniki liczone po zastosowaniu filtrów albo dla wszystkich sal, wynik taki sam.
6. **E2E**: zaktualizuj `repos/rezerwo-e2e/tests/api-rooms.spec.ts` (zob. „Wpływ na inne projekty").

## Co wiadomo o `FinanceWeek` (bez LSP)

- **Z kodu aplikacji:** `LocalDay(DateTimeOffset, TimeZoneInfo)` i `FollowingMidnightUtc(day, zone)` istnieją (`RoomsController.cs:61-62`), biblioteka jest referencją do `api/lib/Rezerwo.Finance.Weeks.dll` (`Rezerwo.Api.csproj:8-9`).
- **Spoza kodu aplikacji, z wcześniejszego pomiaru w tej sesji** (refleksja i wywołania w kontenerze `dotnet`, nie LSP): `LocalDay` zwraca `DateOnly` (dobę kalendarzową, bez progu 06:00), a `Bounds(DateOnly, zone)` zwraca czas lokalny `Unspecified` (poniedziałek 06:00 – następny poniedziałek 06:00). Dla poniedziałku przed 06:00 `LocalDay` i `Bounds` dają już nowy tydzień, wbrew wiki. Dlatego plan nie opiera się na `LocalDay`.
- Wniosek: użycie `FinanceWeek.Bounds` jest możliwe, ale wymaga korekty z kroku 3 i osobnej weryfikacji. Plan wybiera obliczenie w BCL.

## Kryteria akceptacji i testy

Nowy plik: `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`. Wzorzec jak w `HttpSmokeTests`: `new ApiFactory()`, `CreateClient()`, nagłówek `X-User-Id: 1`, odczyt `JsonElement[]` bez nowego typu C#.

1. **Zegar:** `app.Clock.AdjustTime(DateTimeOffset.Parse("2026-11-30T05:30:00Z"))`. `AdjustTime` istnieje w `Microsoft.Extensions.Time.Testing` 9.10.0 i cofa czas (zmierzone), w przeciwieństwie do `SetUtcNow`.
2. **Seed zależy od zegara.** Host startuje przy pierwszym `CreateClient()`, a `SeedAsync` używa `time.GetUtcNow()` (`Program.cs:34`, `SqliteExtensions.cs`). Z odczytu kodu: sale 1-5 (Warszawa) dostają po 4 potwierdzone rezerwacje „nadchodzące" w dniach +1..+5 od daty seeda (godz. 09/11/13/15 UTC), więc w tygodniu testowym mają bazowy licznik 4 (wnioskowane z kodu, nie uruchomione; 20 rezerwacji, `i % 5 + 1`). Sale 6 (nieaktywna, `is_active=0`), 7-9 (Lizbona) nie mają rezerwacji z tego bloku, a rezerwacje historyczne seeda leżą w poprzednim miesiącu (październik, gdy zegar stoi na 30.11), czyli poza tygodniem testowym. Test ma więc albo odczytać stan bazowy przed dosianiem i sprawdzać różnicę, albo dokładnie asercjonować tylko sale Lizbony (7-9) i dla Warszawy `4 + dodane`.
3. **Rezerwacje graniczne wstawiaj bezpośrednio do bazy**, nie przez `POST /bookings`: poniedziałek 06:00 lokalnie leży poza godzinami pracy biura 08:00-20:00, więc API odrzuci (`outside_office_hours`, 422; `BookingService.cs:40-43`, reguła 3 w `zlote-reguly.md`). Połączenie: `app.Services.GetRequiredService<Db>().Open()` (`Db` jest publiczny, `Open()` publiczne). Kolumny `NOT NULL` w `bookings`: `room_id, organizer_id, cost_center_id, title, attendees_count, starts_at_utc, ends_at_utc, status, cost_minor, created_at_utc` (`001_init.up.sql:5`). Użytkownicy 1-12 i centra kosztów 1-4 z seeda. Dostępność Dappera w projekcie testowym przez referencję projektu jest do potwierdzenia przy implementacji; alternatywa to `Microsoft.Data.Sqlite` wprost.
4. **Czas przy zegarze 2026-11-30T05:30Z:** Warszawa (06:30 lokalnie) jest w tygodniu `[2026-11-30T05:00Z, 2026-12-07T05:00Z)`; Lizbona (05:30 lokalnie, przed 06:00) jeszcze w `[2026-11-23T06:00Z, 2026-11-30T06:00Z)`. To jednocześnie test korekty „poniedziałek przed 06:00".
5. **Przypadki:**
   - Warszawa: start `2026-11-30T05:00Z` liczony; `2026-11-30T04:59Z` nieliczony; `2026-12-07T05:00Z` nieliczony.
   - Lizbona: start `2026-11-23T06:00Z` liczony; `2026-11-23T05:59Z` nieliczony; `2026-11-30T06:00Z` nieliczony.
   - Rezerwacja zaczęta przed tygodniem i nachodząca na niego (start przed `start`, koniec po) nieliczona.
   - Rezerwacja `cancelled` w tygodniu nieliczona.
   - Sala aktywna bez rezerwacji: obecna, licznik 0. Sala 6 (nieaktywna) nieobecna.
   - Filtry: `?officeId=2` zwraca tylko sale 7-9; `?equipment=TABLICA` (inna wielkość liter) zwraca te same sale co `tablica`.
   - Identyfikatory są liczbami (`GetInt32()` w `HttpSmokeTests.cs:40`), sale seeda mają `id` 1-9; asercje po dokładnych `id` i licznikach.
   - Pozostałe trasy (`/rooms/{id}/availability`, `/admin/rooms`) bez nowego pola.
6. Odpowiedź czytana jako `JsonElement`; nazwa pola `weekly_booking_count` jest zgodna z konwencją kontraktu (snake_case, zob. `api-rooms.spec.ts`).

## Wpływ na inne projekty

- **`rezerwo-e2e/tests/api-rooms.spec.ts`** asercjonuje dokładny, posortowany zestaw kluczy sali (`capacity, equipment, hourly_rate_minor, id, is_active, name, office_id`). Nowe pole spowoduje jego awarię. Test trzeba zaktualizować: dodać `"weekly_booking_count"` na końcu posortowanej listy. To zmiana kontraktu zamówiona w tickecie, nie ukrywanie regresji. Przed zmianą użytkownik powinien to zaakceptować (`AGENTS.md`: nie zmieniać testów, żeby ukryć regresję).
- **`web/packages/api-client`** mapuje wybrane pola sali (`index.ts:52`), więc dodatkowe pole nie zmienia wyniku mapowania. Czerwony test Unit w `index.test.ts:19` (oczekiwane `office: "Warszawa"`, dostaje `"1"`) jest przygotowaną usterką frontendu; poza zakresem do W5.
- Dokumentacja: `api/README.md` i `context/` nie były przeglądane pod kątem opisu `GET /rooms`; do sprawdzenia przy implementacji.

## Sprzeczności i niezweryfikowane punkty

1. **Oryginał vs. kod:** punkty 2 i 3 oryginalnego planu (typ zwracany przez `LocalDay`, brak przeliczenia strefy) nie są zgodne z kodem ani z regułą tygodnia (zob. tabelę).
2. **`REZ-101-changes.md` vs. kod:** „pobierz strefę przez projekcję `RoomRow`" wymaga `JOIN` z kwalifikacją kolumn; plan wybiera osobny odczyt `offices`.
3. **Kryterium oryginału „Sprawdź Warszawę i Lizbonę w chwili przypadającej między granicami ich tygodni"** jest spełnione przez chwilę 2026-11-30T05:30Z (zob. wyżej).
4. **Niezweryfikowane uruchomieniem w tym planie:** poprawność porównania tekstowego `starts_at_utc` w SQLite na granicy co do sekundy (konwencja zgodna z istniejącym kodem, ale nie uruchamiana; próba spike'a w kontenerze nie powiodła się przez brak natywnej biblioteki SQLite w `dotnet fsi`), bazowe liczniki seeda (z odczytu kodu), dostępność Dappera w projekcie testowym.
5. **Statusy:** tylko `confirmed` i `cancelled` występują w kodzie; inne statusy nie są wykluczone przez schemat.
6. **Wpływ DST:** plan używa `AddDays` na czasie lokalnym; test z tygodniem ze zmianą czasu nie jest w kryteriach (do dodania, jeśli PO chce pokrycie DST).
