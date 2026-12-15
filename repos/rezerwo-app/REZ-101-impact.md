# REZ-101: mapa zależności zmiany początku tygodnia

Zakres: skutki zmiany `GET /rooms` (pole `weekly_booking_count`, tydzień finansowy z wiki) w `rezerwo-app`, `rezerwo-e2e` i `rezerwo-reports`. Kod nie został zmieniony. Nic z poniższego nie było uruchamiane w tej analizie; "ustalone" oznacza przeczytane w pliku, nie wykonane.

Źródło reguły: OpenWiki, wiki `workshop`, `openwiki/week-policy.md`, sekcja `finance-week`: tydzień biura zaczyna się w poniedziałek o 06:00 czasu lokalnego, kończy przed 06:00 następnego poniedziałku, strefa każdego biura, liczone potwierdzone rezerwacje po czasie startu.

## Ustalenia (przeczytane w kodzie lub wiki)

### rezerwo-app

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11` | `RoomsController(Db db)` | Brak `TimeProvider` w konstruktorze. Trzeba go wstrzyknąć; bez tego nie ma zegara do granic tygodnia. |
| `.../RoomsController.cs:20-24` | `List`, zapytanie `RoomRow` | Zapytanie nie pobiera `offices.time_zone` ani nie łączy z `bookings`. Trzeba dołożyć strefę (JOIN `offices`) i licznik. Filtr `officeId` jest w SQL, `equipment` w pamięci (`:31-34`), więc licznik nie może go zmienić, jeśli liczysz po filtrach lub przed nimi spójnie. |
| `.../RoomsController.cs:35-43` | `new Room(...)` | Konstruktor pozycyjny; nowy parametr zmienia każde wywołanie `new Room(` (w `src` i `tests` jedynie tu, wg grepa `Room\b`). |
| `.../Rooms/RoomModels.cs:3-11` | `record Room` | Dodanie `weekly_booking_count` zmienia kontrakt JSON `GET /rooms`. `Room` jest też używany w `AdminRoomsController.cs` (plik ma `Route("admin/rooms")`); nie czytałem go w całości, więc czy zwraca `Room`, jest do sprawdzenia przed implementacją. Plan zakłada "nie zmieniaj odpowiedzi administracyjnych". |
| `.../RoomsController.cs:46-75` | `Availability` | Używa `FinanceWeek.LocalDay` i `FollowingMidnightUtc` jako doby kalendarzowej, nie tygodnia. Zmiana tygodnia go nie dotyka, o ile nie zmienimy `FinanceWeek` (to DLL w `api/lib`, poza zakresem). |
| `api/lib/Rezerwo.Finance.Weeks.dll` (`Rezerwo.Api.csproj:8-9`) | `FinanceWeek.LocalDay/Bounds` | Zgodnie z `REZ-101.md` pkt 1 `LocalDay` ignoruje 06:00 (autor planu zmierzył to w kontenerze). Korekta dla poniedziałku przed 06:00 jest po stronie kontrolera. Nie weryfikowałem tego ponownie. |
| `api/db/migrations/001_init.up.sql:5-6` | `bookings.starts_at_utc TEXT`, `ix_bookings_room_time(room_id, starts_at_utc, ends_at_utc)` | Zliczanie po `starts_at_utc` w zakresie korzysta z istniejącego indeksu (po `room_id` i starcie). Porównanie tekstowe działa tylko przy spójnym formacie zapisu; dziś zapisuje go seed i `BookingService`, plan zakłada tę samą konwencję. |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs:16-18` | `Clock` = `FakeTimeProvider` `2026-12-01T09:00Z` | Testy REZ-101 sterują czasem tędy. Domyślna chwila (wtorek) leży w środku tygodnia, więc nie sprawdza okna pon 00:00-06:00; stąd `AdjustTime` w planie. |
| `api/tests/.../HttpSmokeTests.cs:16,36` | `/rooms`, `/rooms?officeId=2` | Wymagają tylko 200 i nazwy `Tejo`; dodanie pola ich nie łamie. Test smoke jest jednak jedynym dziś pokryciem `GET /rooms`. |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-12` | `OccupancyWindow.ForOffice` | Tydzień od poniedziałku **00:00** lokalnie. Używany tylko w `OccupancyWindowTests.cs` (brak użycia w `src` wg grepa). Sprzeczny z wiki, ale nie wpływa na REZ-101, dopóki ktoś go nie podepnie pod licznik. |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs` | `ForOffice` | Klucz tygodnia po dacie (epoka poniedziałek 2025-01-06), bez 06:00. Brak użyć w `src`. Jeśli kiedyś zbuduje się cache licznika na tym kluczu, rotuje o północy, nie o 06:00. |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs` | `Build` (ISO week) | Tydzień ISO po dacie lokalnej. Inna definicja tygodnia, bez związku z licznikiem; nie ruszać. |
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs` | `NextWeeklyOccurrence` | +7 dni; to powtarzanie, nie granica tygodnia. Bez wpływu. |
| `web/packages/api-client/src/index.ts:48-53` | `ApiRoom`, `mapRoom` | `mapRoom` składa obiekt z wybranych pól, więc nowe pole z API zostanie zignorowane i nic się nie zepsuje. Wyświetlenie to osobne zadanie (poza zakresem REZ-101). |

### rezerwo-e2e

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `tests/api-rooms.spec.ts:13-23` | test "GET /rooms zwraca uzgodniony zestaw pól sali" | `toEqual` na dokładnej liście 7 kluczy. Po dodaniu `weekly_booking_count` **ten test padnie**, ale tylko gdy ustawiono `REZERWO_API_URL` (projekt `api` istnieje wtedy w `playwright.config.ts:24-28`). Bez zmiennej jest pomijany, więc zielony `npm test` niczego nie dowodzi. |
| `tests/admin-rooms.spec.ts:11-16` | nagłówki tabeli sal | Test działa na danych próbnych frontendu, nie na API; zmiana API go nie dotyka. Zmieni się dopiero przy pokazaniu licznika w UI (inne zadanie). |
| `tests/fixtures/occupancy-response.ts` | `occupancyResponse` (`bookings_in_week`, granice `22:59:59Z`/`23:00:00Z`) | Fixture opisuje tydzień od północy lokalnej Warszawy. Żaden spec go nie importuje (grep po `tests/`), więc nic nie łamie, ale jest kontrprzykładem wobec wiki (06:00). |
| `tests/fixtures/dashboard-calendar.ts`, `finance-csv.ts`, `recurring-booking.ts`, `admin-kpi.json` | `firstDayOfWeek`, CSV, `weeklySeries`, `summaryGroups` | Również nieimportowane przez specy; inne definicje tygodnia/grup (ISO, północ). Bez wpływu na wynik testów. |

### rezerwo-reports

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `raport_tygodniowy.py:20-25` | `_week_bounds` | Tydzień od poniedziałku **00:00** lokalnie. Po zmianie w API raport i `weekly_booking_count` dadzą różne liczby dla rezerwacji w oknie pon 00:00-06:00 (i na końcu tygodnia). Nie ma wspólnego kodu, więc nic nie padnie; rozjazd jest cichy. |
| `definicje.md` ("Week", "Bookings in a week") | definicja metryki | Mówi 00:00 poniedziałek do końca niedzieli; wiki mówi 06:00. Nazwa pola w innych systemach: `bookings_in_week`. Plan REZ-101 używa `weekly_booking_count`. |
| `tests/test_raport.py:43-54, 65-75` | `test_report_shows_new_week_at_0030_on_monday_office_time`, `test_boundary_and_dst_week_end_are_local_boundaries` | Asercje zakładają granicę 00:00 (np. 23:30 UTC = nowy tydzień). Zostaną zielone, dopóki raportu nie zmieni się na 06:00; wtedy te dwa testy trzeba zmienić świadomie. |
| `sql/manager_digest.sql`, `sql/room_history.sql`, `sql/office_utilization.sql`, `sql/data_freshness.sql`, `exports/*.py` | zapytania/eksport | Odwołują się do `room_occupancy_day`, `booking_fact`, `room_source`, których nie ma w `rezerwo-app/api`, `web` ani `rezerwo-e2e` (grep, 0 trafień). Liczą tygodnie po dacie/ISO/`date_trunc`. Z REZ-101 nie dzielą ani kodu, ani tabel. |

### Reguły z ticketów i wiki istotne dla zakresu

- `tickets/REZ-100.md`, reguła 6: dzień i tydzień w strefie biura. Zgodne z planem.
- `tickets/REZ-100.md`, reguła 9: liczniki i statystyki sali widzi tylko office manager biura sali i administrator, "dotyczy to także odczytu przez API". `RoomsController` nie ma atrybutu `[Authorize]` ani kontroli roli (przeczytane w pliku), a `api-rooms.spec.ts` wywołuje `/rooms` jako `X-User-Id: 1`, czyli zwykły użytkownik. Dodanie licznika do `GET /rooms` ujawni go pracownikom. To sprzeczność planu z regułą 9, patrz niżej.
- `tickets/REZ-100.md`, story 1: "później" zgodność z raportem tygodniowym (ten sam licznik = ta sama liczba). Przy różnych definicjach tygodnia (06:00 vs 00:00) ten warunek nie będzie spełniony.

## Sprzeczności do rozstrzygnięcia przez uczestnika (nie zgaduję)

1. **06:00 (wiki) vs 00:00 (`definicje.md`, `raport_tygodniowy.py`, `OccupancyWindow`, fixture e2e).** Wiki jest źródłem reguły dla REZ-101, ale raport z `rezerwo-reports` nazywa metrykę tak samo. Trzeba zdecydować, czy raport/definicje mają być wyrównane (osobne zadanie) czy REZ-101 ma świadomie się rozjechać.
2. **Reguła 9 (REZ-100) vs publiczny `GET /rooms`.** Plan nie wspomina o autoryzacji. Opcje do decyzji: ukryć pole dla pracownika, osobna trasa, albo zaakceptować wyjątek.
3. **Nazwa pola: `weekly_booking_count` (plan) vs `bookings_in_week` (`definicje.md`).** `definicje.md` mówi wprost, że API ma używać `bookings_in_week`.

## Przypuszczenia (niezweryfikowane)

- Że `AdminRoomsController` nie zwraca typu `Room` (nie czytałem pliku w całości).
- Że `mapRoom` w `api-client` wystarczy bez zmian; `index.test.ts` używa `toEqual` na wyniku `getRooms()`, ale `mapRoom` buduje obiekt z konkretnych pól, więc raczej nie zareaguje. Nie uruchamiałem testu.
- Że zmiana nie wpływa na wydajność: indeks `ix_bookings_room_time` pasuje do zliczania po `room_id` i `starts_at_utc`, ale nie mierzyłem planu zapytania ani liczby sal. Wymaganie "stan nie starszy niż minuta" (REZ-100, wymaganie 4) nie dotyczy REZ-101 wprost.
- Różnica 2 h dla Warszawy latem w `Bounds` (z `REZ-101.md` pkt 2) jest wnioskowana, nie zmierzona.
- Że `X-User-Id: 1` jest zwykłym pracownikiem; wynika z zachowania testu smoke i specu, nie sprawdziłem seeda użytkowników.

## Co sprawdzić po implementacji

- `./check.sh api` (testy REZ-101 w `WeeklyRoomCountTests.cs`).
- `REZERWO_API_URL=... npm test -- --project api` w `rezerwo-e2e`; spodziewana zmiana oczekiwanej listy pól.
- `pytest` w `rezerwo-reports`; ma pozostać zielone, dopóki raport nie zostanie świadomie zmieniony.
