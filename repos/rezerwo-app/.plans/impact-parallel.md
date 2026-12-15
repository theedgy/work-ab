# REZ-101: mapa wpływu na rezerwo-app, rezerwo-e2e i rezerwo-reports

Zmiana: `GET /rooms` zwraca `weekly_booking_count` (int, 0 bez rezerwacji). Liczone są rezerwacje `status='confirmed'` z `starts_at_utc` w tygodniu biura: poniedziałek 06:00 czasu lokalnego biura do następnego poniedziałku 06:00 (początek włącznie, koniec wyłącznie, strefa per biuro).
Podstawa: `.plans/REZ-101-with-lsp.md`. Reguła tygodnia pochodzi z tego planu (OpenWiki `workshop`, `openwiki/week-policy.md`, `finance-week`); w tej analizie nie była odczytywana ponownie.

Metoda: trzech niezależnych podagentów, tylko odczyt, po jednym na projekt. Fakty = odczytane w kodzie przez agenta; wnioski = interpretacja. Nic nie uruchamiano (`dotnet`, `npm`, kontenery, LSP).

## Podsumowanie

| Projekt | Wpływ | Wymaga zmian |
| --- | --- | --- |
| rezerwo-app (api) | bezpośredni | tak: `RoomsController`, `RoomModels`, testy HTTP |
| rezerwo-app (web) | pośredni, opcjonalny | nie, dopóki UI poza zakresem; pole jest po cichu gubione przez `mapRoom` |
| rezerwo-e2e | bezpośredni | tak: `tests/api-rooms.spec.ts` (asercja dokładnego zestawu pól) |
| rezerwo-reports | brak zależności technicznej, rozbieżność definicji tygodnia | decyzja: raport liczy tydzień od 00:00, API od 06:00 |

## rezerwo-app

### Miejsca do zmiany

| Plik | Zmiana |
| --- | --- |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11` | `TimeProvider time` w konstruktorze (singleton w `Program.cs:10`, wstrzykiwany już w `BookingService`, `BillingService`, `MaintenanceService`) |
| `RoomsController.cs:20-24` | `JOIN offices o ON o.id=r.office_id`, kolumna `o.time_zone`; zachować `is_active=1` i filtr `officeId` |
| `RoomsController.cs:78-86` | `RoomRow` (`file sealed record`) + `time_zone` |
| `RoomsController.cs:35-43` | jedyne `new Room(...)` w `src`; przekazać licznik |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `int weekly_booking_count` na końcu rekordu `Room`; nazwa dosłownie snake_case, bo serializacja idzie po nazwach właściwości (brak naming policy) |
| `README.md:109` | opcjonalnie: opis pola przy `GET /rooms?officeId=` (dziś bez opisu pól) |

### Zależności

- `Rezerwo.Finance.Weeks.dll` jest już w `Rezerwo.Api.csproj:8-10`, a `using Rezerwo.Finance.Weeks;` w `RoomsController.cs:6`. `FinanceWeek` jest dziś używany tylko w `Availability` (`:61-62`: `LocalDay`, `FollowingMidnightUtc`).
- Granice różnią się per biuro (Warszawa, Lizbona), więc jeden para `start/end` na całą listę nie wystarczy: zapytanie zbiorcze `GROUP BY room_id` per strefa albo podzapytanie z parametrami per biuro.
- Daty: parametry `DateTime` UTC, jak w `BookingService.cs:48` i `RoomsController.cs:65`; `starts_at_utc` to `TEXT`, więc porównanie jest tekstowe i wymaga tego samego formatu (wniosek z kodu, potwierdzić testem granicznym).
- Schemat: bez nowej migracji (są `001_init`, `002_billing`); indeks `ix_bookings_room_time(room_id, starts_at_utc, ends_at_utc)` pokrywa zapytanie.
- Granice liczyć w czasie lokalnym i dopiero potem `ConvertTimeToUtc`; `7*24h` na UTC jest błędne w tygodniu zmiany czasu.

### Pułapki

- `Rooms/OccupancyWindow.ForOffice` liczy od 00:00, nie od 06:00 (`OccupancyWindow.cs:5-12`); jedyny test: `OccupancyWindowTests.cs:13-16`. Nie używać, nie zmieniać.
- `FinanceWeek.LocalDay` zwraca dobę kalendarzową i ignoruje 06:00; korekta poniedziałku przed 06:00 jest w planie, krok 3.
- Nie zbadano: `Maintenance/OccupancyCacheKey.cs` (czy woła `ForOffice`), szczegółów `api/tools/DbAdmin/Program.cs`.

### web (pośredni)

- `web/packages/api-client/src/index.ts:51-53` `mapRoom` buduje `Room` pole po polu, więc nowe pole API jest ignorowane bez błędu. `getRooms` (`:76`) nie przekazuje `officeId` ani `equipment`.
- Jeśli UI zacznie pokazywać licznik: `Room` (`:1`), `ApiRoom` (`:48`), `mapRoom`, `sampleRooms` (`:7`), `createRoom` (`:89-91`), test `index.test.ts:10-26` (`toEqual` na pełnym obiekcie).
- `BookingPage.tsx` i `AdminPage.tsx` używają `Room` bez licznika; zmiana opcjonalnego pola ich nie łamie.

### Luki w testach (`Rezerwo.Api.Tests`)

- Dziś `GET /rooms` pokrywa tylko status 200 i `name` (`HttpSmokeTests.cs:16-21, 36-37`). Nic nie sprawdza treści odpowiedzi.
- Do dodania (zgodnie z planem, sekcja Testy): 0 dla sali bez rezerwacji; `cancelled` nie liczona; granice Warszawa/Lizbona (`2026-11-30T05:00Z` itd.); korekta poniedziałku przed 06:00 przy zegarze `2026-11-30T05:30Z`; rezerwacja nachodząca na tydzień; filtry `officeId`, `equipment`; odpowiedź czytana jako `JsonElement`.
- Zegar: `ApiFactory.cs:16-28` (`FakeTimeProvider`, domyślnie `2026-12-01T09:00Z`); `AdjustTime` po `CreateClient()`.
- Rezerwacje graniczne wstawiać SQL-em bezpośrednio, nie przez `POST /bookings`.
- `AGENTS.md` API wymaga testu HTTP albo uzasadnienia przy zmianie zapytania lub kontraktu.
- Niezmierzone (z planu): `Bounds` dla dat w środku tygodnia, przejście DST.

## rezerwo-e2e

### Fakty

- Przeszukano całe repo (14 plików śledzonych). Zero trafień dla `toMatchSnapshot`, `page.route`, `route.fulfill`, `setSystemTime`, `useFakeTimers`, `page.clock`.
- `tests/api-rooms.spec.ts:3-24` to jedyny test HTTP `GET /rooms`: status 200, niepusta tablica, `expect(Object.keys(room).sort()).toEqual([...])` na 7 polach (`capacity, equipment, hourly_rate_minor, id, is_active, name, office_id`, `:13-22`). Nie sprawdza wartości ani filtrów.
- `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts`: UI na mocku (`api-client/src/index.ts:31`, tryb `mock` gdy `NEXT_PUBLIC_API_MODE !== "api"`; `getRooms` zwraca `sampleRooms`). Zmiany nie widzą.
- `playwright.config.ts:23-25`: projekt `api` powstaje tylko przy `REZERWO_API_URL`. `.github/workflows/rooms-ci.yml:44-49` go nie ustawia ani nie startuje API.
- `README.md:44` opisuje test jako „checks the exact field set of GET /rooms”; `:47` komenda `--project api`.

### Zmiany

- `tests/api-rooms.spec.ts:14-22`: dopisać `weekly_booking_count` do listy (po `office_id` w kolejności alfabetycznej). Test pęknie deterministycznie po zmianie API, o ile jest uruchomiony z `REZERWO_API_URL`.
- `README.md:44`: zaktualizować opis zestawu pól.
- Testy UI: bez zmian.

### Luki

- Test kontraktowy jest w CI nieaktywny: ani obecny kontrakt, ani zmiana nie są pilnowane w PR (wniosek z konfiguracji).
- Brak e2e dla: wartości licznika (int, 0), Warszawa vs Lizbona (seed: Lizbona, sale 7-9, bez rezerwacji), granic tygodnia i DST, `confirmed` vs `cancelled`, filtrów `officeId`/`equipment`, braku pola w `admin/rooms` i `availability`.
- Czy zegar API da się zamrozić z e2e: nieustalone (nie czytano kodu API w tym projekcie). Bez tego asercje wartości zależą od zegara systemowego.
- Nieużywane fixtury (brak importów w `tests/`) z innymi regułami tygodnia: `fixtures/occupancy-response.ts:1-9` (północ Warszawy, `bookings_in_week`), `fixtures/finance-csv.ts:9` (kalendarzowy), `fixtures/admin-kpi.json:4-7` (P52/P53), `support/booking-summary.ts:2-5` (poniedziałek bez 06:00 i bez strefy). Nie kopiować do testu REZ-101.

## rezerwo-reports

### Fakty

- Przeszukano całe repo (15 plików). Brak `/rooms`, `weekly_booking_count`, `06:00`, `requests`, `urllib`, `http`. Raport czyta SQLite bezpośrednio (`raport_tygodniowy.py:43-54`); `AGENTS.md:3-4` zakazuje zależności od aplikacji.
- Własna definicja tygodnia: poniedziałek 00:00 do niedzieli, strefa biura (`definicje.md:7,11`; `raport_tygodniowy.py:20-25` `_week_bounds` z `time.min`; `:65` `start <= booking < end`). „Dziś” = data lokalna biura (`:63`).
- `definicje.md:3`: inne systemy mają dawać te same wyniki. `definicje.md:23`: pole nazywa się `bookings_in_week` (REZ-101 używa `weekly_booking_count`).
- Inne okna: `exports/finance_partition.py:4,8` (epoka `2025-01-06`, tylko `date`), `exports/rolling_activity.py:5` (7 dni kroczące), `sql/data_freshness.sql:3`, `sql/manager_digest.sql:5-7` (dni lokalne), `sql/room_history.sql:3` (`%W`), `sql/office_utilization.sql:3` (`date_trunc('week')`, składnia PostgreSQL).
- Tabele spoza schematu aplikacji: `room_occupancy_day`, `booking_fact`, `room_source`.

### Wnioski

- REZ-101 niczego tu technicznie nie psuje.
- Rozbieżność definicji: po zmianie API liczy tydzień od 06:00, raport i `definicje.md` od 00:00. Rezerwacje z poniedziałku 00:00-05:59 trafią do różnych tygodni. Decyzja zespołu: ujednolicić (raport → 06:00) albo świadomie zostawić dwie definicje i opisać różnicę.
- Jeśli ujednolicać: `definicje.md:7,11,23`; `raport_tygodniowy.py:22,24` i `:63` (wyznaczanie bieżącego tygodnia musi uwzględnić 06:00), opis `--tydzien` (`:28-35`); `exports/finance_partition.py`, `sql/manager_digest.sql`, `sql/room_history.sql`, `sql/office_utilization.sql` wymagają osobnej decyzji (agregacje po dacie nie odtworzą granicy 06:00; eksporty są poza zakresem REZ-101).

### Luki w testach

- Brak testu granicy 06:00 (05:59 / 06:00).
- `tests/test_raport.py:43-54, 65-75` kodują 00:00; po zmianie reguły do przepisania.
- Jedno biuro w testach (Warszawa), brak testu wielu stref; brak testów SQL i `rolling_activity.py`; brak testu parsera `_utc` (spacja, brak strefy); brak testu zgodności z kontraktem API.

## Rozbieżności i niepewności

- Plan mierzył `FinanceWeek.Bounds` refleksją w kontenerze `dotnet` (`[2026-11-30 06:00, 2026-12-07 06:00)` dla poniedziałku); agent `rezerwo-app` nie miał jej sygnatury (brak dekompilatora, brak użyć w `src`). Do implementacji obowiązuje plan.
- `DST nie zagraża granicy 06:00` (reports) to wiedza ogólna, nie pomiar; plan też zostawia DST niezmierzone.
- Ticket `tickets/REZ-101.md` nie podaje granicy tygodnia ani 06:00; `context/foundation/zlote-reguly.md` nie zawiera reguły tygodnia. Źródłem jest wyłącznie OpenWiki.
- Nieustalone: czy `OccupancyCacheKey.cs` zależy od `OccupancyWindow`; czy zegar API da się zamrozić z poziomu e2e.
