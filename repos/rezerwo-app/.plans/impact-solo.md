# REZ-101: analiza wpływu zmiany (rezerwo-app, rezerwo-e2e, rezerwo-reports)

Podstawa: `.plans/REZ-101-with-lsp.md` (zmiana: pole `weekly_booking_count` w `GET /rooms`, tydzień od poniedziałku 06:00 czasu biura).
Analiza statyczna, jeden wątek. Nie uruchamiano testów ani kodu (lokalny `dotnet` ma tylko SDK 11, `global.json` wymaga 10; kontenera nie startowano).
Każdy fakt ma oznaczoną metodę: **odczytane** (linia w kodzie), **grep**, **niezmierzone** (wniosek bez uruchomienia).

## 1. Wnioski do decyzji przed implementacją

| # | Problem | Dowód | Co zrobić |
| --- | --- | --- | --- |
| 1 | **Sprzeczność definicji tygodnia.** OpenWiki: tydzień od pon. 06:00. `rezerwo-reports/definicje.md`, `raport_tygodniowy.py` i `occupancy-caption.ts`: od pon. 00:00. Po zmianie API i raport podadzą różne liczby dla tej samej sali. | wiki `workshop`, `openwiki/week-policy.md`, `finance-week` (odczytane w tej sesji); `definicje.md:5-11` ("Other systems that show these same figures should give the same results"); `raport_tygodniowy.py:_week_bounds` | Wskazać sprzeczność uczestnikowi (reguła z `AGENTS.md`). Plan słusznie idzie za wiki; nie zmieniać `rezerwo-reports` bez osobnej decyzji. |
| 2 | **Nazwa pola.** `definicje.md:23` mówi, że systemy ujawniające tę metrykę jako pole (API, eksporty) nazywają ją `bookings_in_week`. Plan używa `weekly_booking_count`. Fixture e2e `occupancy-response.ts` też ma `bookings_in_week`. | odczytane | Rozstrzygnąć nazwę przed kodem; ticket jej nie podaje. Zmiana nazwy po fakcie dotknie kontraktu w dwóch repo. |
| 3 | **Krok 3 planu używa `Bounds(day)` dla każdego dnia**, a sekcja „Otwarte" twierdzi, że tylko dla poniedziałku lub niedzieli. `day` to wynik `LocalDay`, czyli dowolny dzień tygodnia (wt-sb też). Zmierzone były tylko `Bounds(poniedziałek)` i `Bounds(niedziela)`. | `REZ-101-with-lsp.md`, krok 3 vs „Otwarte"; pomiary z planu | Zmierzyć `Bounds` dla wt-sb przed implementacją (reflection w kontenerze `dotnet`) albo wyliczać granice samemu. Do czasu pomiaru: niezmierzone. |
| 4 | **Rooms CI nie uruchamia testów .NET ani kontraktu API.** Workflow ma tylko `unit` (vitest w `rezerwo-app/web`) i `e2e` (`npm test` w `rezerwo-e2e` bez `REZERWO_API_URL`, więc projekt `api` jest pominięty). | `.github/workflows/rooms-ci.yml`; `playwright.config.ts` (projekt `api` tylko przy `apiUrl`) | Zielone CI nie dowodzi poprawności zmiany. Testy `Rezerwo.Api.Tests` uruchomić lokalnie (`./check.sh api`) i pokazać wynik. |

## 2. rezerwo-app

### Miejsca wymagające zmian (zgodnie z planem)

| Plik | Zmiana | Metoda |
| --- | --- | --- |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `TimeProvider` w konstruktorze, `JOIN offices`, `time_zone` w `RoomRow`, granice per biuro, `COUNT` per sala | odczytane: dziś `RoomsController(Db db)`, zapytanie bez `offices` |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs` | pole w `Room` | odczytane |
| `api/tests/Rezerwo.Api.Tests/` | nowy plik testów (np. `WeeklyRoomCountTests.cs`, jak w `REZ-101-changes.md`) | odczytane |

### Zależności i skutki uboczne

- **`Room` ma jednego producenta**: `new Room(` występuje tylko w `RoomsController.List` (grep po `src`, `tests`, `tools`). Dodanie parametru pozycyjnego nie psuje innych miejsc kompilacji.
- **`OfficesController` importuje `Rezerwo.Api.Rooms`, ale używa tylko `Office`**, nie `Room` (odczytane). Brak wpływu.
- **`TimeProvider` jest już w DI** (`Program.cs:10`, singleton); `ApiFactory` podmienia go na `FakeTimeProvider` (`ApiFactory.cs`). Wstrzyknięcie do kontrolera nie wymaga zmian w rejestracji.
- **Dostęp do `/rooms`**: kontroler bez `[Authorize]`, ale `HttpSmokeTests` wysyła `X-User-Id`. Nowe pole nie zmienia modelu autoryzacji. Zasada 9 z `zlote-reguly.md` (widoczność szczegółów) dotyczy rezerwacji; licznik jest agregatem bez danych osobowych. Do potwierdzenia przez uczestnika, czy każdy użytkownik ma widzieć liczniki sal swojego biura i obcych.
- **`OccupancyWindow.ForOffice`** liczy tydzień od 00:00 i ma własny test (`OccupancyWindowTests`). Nie jest używany w `src` poza definicją (grep). Nie reużywać do tej funkcji; zostawić nietknięty.
- **`OccupancyCacheKey`** (`Maintenance`) buduje klucz tygodnia od poniedziałku (epoka 2025-01-06, data lokalna) i nie jest używany w `src` ani testach (grep). Nie wpływa na zmianę, ale to kolejna kopia definicji tygodnia „od północy".
- **Frontend (`web/packages/api-client`)**: `mapRoom` buduje `Room` z wybranych pól, więc nowe pole jest ignorowane. Test `index.test.ts` porównuje wynik `getRooms()` przez `toEqual` z odwzorowanym obiektem, więc nie złamie się. Zmiana jest zgodna wstecz; UI jest poza zakresem ticketu.
- **`AdminRoomsController`** zwraca `new { id }` i nie używa `Room` (odczytane). Poza zakresem.
- **Dokumentacja**: `api/README.md` i `README.md` nie były czytane pod kątem opisu `GET /rooms`. Sprawdzić grepem przed commitem, czy opisują pola odpowiedzi (niezweryfikowane).

### Ryzyka techniczne w implementacji

- **Format `starts_at_utc` (TEXT).** Seed i serwisy zapisują `DateTime` przez parametr Dapper; surowy SQL w teście wstawiłby własny łańcuch. Porównanie `>= @start AND < @end` na TEXT jest leksykograficzne, więc rozbieżność formatu (`T`/spacja, sufiks `Z`, ułamki) może zmienić wynik na granicy co do sekundy. **Niezmierzone.** Raport Pythona ma osobną funkcję `_utc` tolerującą oba formaty, co sugeruje, że mieszane formaty zdarzały się w danych. Test graniczny wstawiać tym samym mechanizmem co seed (parametr `DateTime` UTC), nie literałem tekstowym, i potwierdzić uruchomieniem.
- **Granice per biuro**: liczyć raz na biuro, nie na salę (dwa biura w seedzie: Warszawa, Lizbona).
- **Czas letni/zimowy**: `ConvertTimeToUtc` na lokalnym `Kind=Unspecified` z `Bounds`. Dla tygodnia ze zmianą czasu (Warszawa 2027-03-28) niezmierzone; 06:00 nie wpada w lukę ani w nakładkę (zmiana o 02:00/03:00), więc ryzyko niskie, ale przypadek warto wstawić w test.
- **`LocalDay` zwraca dobę kalendarzową** (pomiar z planu), stąd korekta dla poniedziałku przed 06:00. Dokładnie 06:00:00 to początek nowego tygodnia (`>=`); wymaga asercji w teście (`localNow.TimeOfDay < 06:00`).

## 3. rezerwo-e2e

| Plik | Wpływ | Metoda |
| --- | --- | --- |
| `tests/api-rooms.spec.ts` | **Złamie się.** Asercja `Object.keys(room).sort()` na dokładnym zestawie 7 pól; nowe pole zrobi różnicę. Uruchamia się tylko z `REZERWO_API_URL`, więc w CI jest pominięty (zob. punkt 4 powyżej). | odczytane |
| `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` | Bez wpływu: działają na danych przykładowych, bez API (README e2e). Kolumny tabeli sal bez zmian, bo UI poza zakresem. | odczytane |
| `tests/fixtures/occupancy-response.ts` | Fixture z `bookings_in_week` i granicą północy (`2026-12-13T23:00:00Z`). Nie jest importowany przez żaden test (grep po nazwach `occupancyResponse`/`occupancyAt`). Bez wpływu, ale utrwala nazwę pola i tydzień od 00:00. | grep |
| `tests/fixtures/admin-kpi.json` | Okno tygodnia ISO (`2026-P53`) i przejście o północy; również nieużywany (grep). Bez wpływu. | grep |

Zmiany w e2e: zaktualizować listę kluczy w `api-rooms.spec.ts` (o ostateczną nazwę pola) i README e2e, jeśli opisuje zestaw pól. `rezerwo-e2e/AGENTS.md` zabrania zmian domenowych w tym repo; aktualizacja kontraktu testowego nią nie jest, ale zasługuje na potwierdzenie uczestnika.

## 4. rezerwo-reports

Kod i testy nie czytają API, tylko schemat SQLite (`AGENTS.md`), więc **zmiana API nie łamie żadnego testu** (`test_raport.py`, `test_export_contract.py`).

Wpływ jest semantyczny:

- `definicje.md` definiuje tydzień jako pon. 00:00 - nd. koniec dnia i oczekuje zgodności z „innymi systemami". Po REZ-101 API liczy od 06:00. Różnica dotyczy rezerwacji startujących w poniedziałek 00:00-06:00 czasu biura (dla seedu i godzin pracy 08:00-20:00 zasada 3 praktycznie je wyklucza przy `POST /bookings`, ale nie przy danych wstawionych inaczej; niezmierzone na danych).
- Test `test_report_shows_new_week_at_0030_on_monday_office_time` utrwala zachowanie 00:30 = nowy tydzień. Zgodnie z wiki byłoby to nadal poprzedni tydzień. Nie ruszać bez decyzji z punktu 1.
- `sql/manager_digest.sql`, `sql/office_utilization.sql`, `sql/room_history.sql`, `exports/*.py`: tygodnie liczone po północy lub według innych kluczy (`%W`, epoka 2025-01-06, okno 7 dni kroczące). Nie dotyczą REZ-101 (grep po nazwach pól; zero odwołań do `/rooms`), ale to kolejne rozbieżne definicje „tygodnia" w repo.

## 5. Luki w testach

### Luki w planie testów (`REZ-101-with-lsp.md`)

1. **`Bounds` dla wt-sb** nie ma żadnego przypadku (punkt 3 w sekcji 1). Dodać przypadek: zegar np. w środę dla obu biur.
2. **Dokładnie poniedziałek 06:00:00 lokalnie** (`localNow.TimeOfDay == 06:00`) i 05:59:59: oba brzegi korekty z kroku 3. Plan testuje tylko 05:30Z.
3. **Niedziela** jako „dziś" (korekta nie obejmuje; `LocalDay`=niedziela → `Bounds` z poprzedniego poniedziałku): brak przypadku.
4. **Zmiana czasu** jest oznaczona w planie jako „jeśli zakres pozwoli". Zalecane: jeden przypadek dla Warszawy w tygodniu 2027-03-22..29.
5. **Biura w różnych strefach przy tym samym `now`**: plan ma go (Warszawa vs Lizbona o 05:30Z), dobrze. Brak natomiast przypadku, w którym rezerwacja wpada do tygodnia Lizbony, a poza tygodniem Warszawy (lub odwrotnie), z oczekiwanymi licznikami po obu stronach.
6. **Format zapisu `starts_at_utc`** na granicy (patrz ryzyka): test powinien wstawiać wiersz tą samą ścieżką co seed i dowodzić granicy co do sekundy (`04:59:59Z` vs `05:00:00Z`), nie tylko co do minuty.
7. **Kompatybilność odpowiedzi**: plan sprawdza pole i filtry; dodać asercję, że pozostałe 7 pól `Room` i `availability` są bez zmian (tylko nazwy kluczy z `JsonElement`).
8. **Nieaktywna sala z rezerwacjami** (Bzura, 4 rezerwacje w listopadzie, nie w testowanym tygodniu): nie ma jej w odpowiedzi, ale żaden przypadek nie dowodzi, że rezerwacje nieaktywnej sali w testowanym tygodniu jej nie dodają. Wstawić rezerwację dla sali 6 w tygodniu.
9. **Status inny niż `confirmed`/`cancelled`**: schemat go nie ogranicza (plan), a wiki mówi „confirmed". Test nie jest potrzebny, ale zapis `status='confirmed'` w zapytaniu jest tu jedyną zaporą.

### Luki systemowe (poza planem)

- **Rooms CI nie uruchamia `dotnet test`** (sekcja 1, pkt 4): nowe testy .NET nie mają bramki w PR.
- **Kontrakt `GET /rooms` w e2e jest pomijany bez `REZERWO_API_URL`**; nikt go nie złapie w CI.
- **Brak testu zgodności API z raportem** (ta sama sala, ta sama liczba): dwie niezależne implementacje tygodnia, różne definicje.
- **`occupancy-caption.ts`** (UI, tydzień od północy UTC bez strefy biura) nie ma w `web` ani jednego użycia (grep); pułapka na przyszły ticket UI, nie dla REZ-101.

## 6. Podsumowanie zakresu

- Pliki do zmiany: 2 produkcyjne (`RoomsController.cs`, `RoomModels.cs`), 1 nowy plik testów, 1 asercja kontraktu w `rezerwo-e2e/tests/api-rooms.spec.ts` (+ opcjonalnie opis w README e2e).
- Bez zmian: `rezerwo-reports` (do decyzji uczestnika), `web`, `AdminRoomsController`, `Availability`, `Billing`, `OccupancyWindow`.
- Do rozstrzygnięcia przed implementacją: sprzeczność definicji tygodnia (1), nazwa pola (2), pomiar `Bounds` dla wt-sb (3).
