# Projekty Rezerwo

Katalog `repos/` zawiera trzy projekty Rezerwo: `rezerwo-app`, `rezerwo-e2e` i `rezerwo-reports`.

Przed pracą przeczytaj [README warsztatu](README.md) i instrukcje w odpowiednim projekcie. Nie synchronizuj tych projektów z osobnymi repozytoriami upstream.

Bieżące zadanie: `repos/rezerwo-app/tickets/REZ-101.md`. Plany: `repos/rezerwo-app/.plans/REZ-101.md` i `repos/rezerwo-app/.plans/REZ-101-changes.md`. Nie przeglądaj `backup/`, chyba że uczestnik wyraźnie o to poprosi.

Publikuj tylko na własny fork, po zgodzie uczestnika. Jeden PR do `jploskonka/work-ab:main`; nie scalaj go. Sprawdzaj Rooms CI dla bieżącej wersji PR-a na karcie **Checks** w repozytorium warsztatu. Nie diagnozuj ani nie naprawiaj przygotowanych usterek frontendu przed W5. W W5 uzyskaj raz, przed rozpoczęciem, wyraźną zgodę na cykl napraw, commitów i pushy na gałąź PR. Zmieniaj wyłącznie kod aplikacji. Jeśli narzędzie wymaga zgody, poczekaj na nią; poza tym nie wymagaj przeglądu każdej iteracji. Pokaż końcowy diff i status CI do przeglądu.

Uruchom środowisko z katalogu głównego: `docker compose up -d --build --wait`. OpenWiki działa pod `http://127.0.0.1:8787/mcp`.

## OpenWiki MCP

Serwer `openwiki` jest zarejestrowany w `.mcp.json` (typ `http`, `http://127.0.0.1:8787/mcp`) i wymaga działającego kontenera `openwiki` z `docker compose up -d --build --wait`. Nie dopisuj go do ustawień użytkownika ani nie rejestruj drugi raz.

- Reguły biznesowe i polityki (np. definicja tygodnia finansowego) bierz z OpenWiki, nie z historii Gita, danych `.docker` ani lokalnej kopii wiki. Nie odświeżaj lokalnego snapshotu wiki.
- Narzędzia: `openwiki_search` (parametr `query`, wiki `workshop`) znajduje stronę i sekcję; `openwiki_read` czyta stronę lub wskazane sekcje po ich ID.
- W odpowiedzi i w planie podaj źródło: wiki, stronę i sekcję (np. `workshop`, `openwiki/week-policy.md`, `finance-week`).
- Gdy wiki nie odpowiada na pytanie albo jest sprzeczna z kodem, tickietem lub planem, nie zgaduj: wskaż sprzeczność uczestnikowi.

Aby znaleźć definicję C#, uruchom z `repos/rezerwo-app` polecenie `docker compose -f ../../compose.yml exec -T dotnet csharp-definition PLIK WIERSZ KOLUMNA`. Podaj ścieżkę względem `repos/rezerwo-app`; numeruj od 1. Dopisz `metody`, aby wypisać metody z dokumentu definicji. To polecenie powłoki, nie wbudowane narzędzie LSP Claude Code.
