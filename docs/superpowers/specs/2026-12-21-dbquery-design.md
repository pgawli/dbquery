# dbquery — projekt (2026-12-21)

## Cel
Lekkie narzędzie desktopowe (Windows i Linux) do łączenia się z Firebirdem, pisania i wykonywania SQL,
oglądania wyników w tabeli i świadomego zarządzania transakcją. Hasła muszą być przechowywane bezpiecznie.

## Podejścia
| Wariant | Zalety | Wady |
|---|---|---|
| **.NET 10 + Avalonia** (wybrany) | jeden kod na oba systemy, zarządzany sterownik Firebirda, AvaloniaEdit | DataGrid skromniejszy niż w WinForms/WPF |
| Tauri/Electron + Monaco | najlepszy edytor | słabsze sterowniki Firebirda, dwie warstwy |
| Java + Jaybird | dojrzały sterownik | więcej pracy przy UI |

Wybór użytkownika: .NET + Avalonia, po potwierdzeniu, że framework jest na licencji MIT. Nie używamy płatnego Avalonia Accelerate.

## Stos
- .NET 10, Avalonia, `Avalonia.Controls.DataGrid`, AvaloniaEdit, `FirebirdSql.Data.FirebirdClient` (stabilna wersja, nie alpha).
- Jeden projekt aplikacji i jeden projekt testów. Cały kod zależny od Firebirda w jednym folderze.
- Pierwszy krok planu: sprawdzić pliki LICENSE pakietów oraz połączenie sterownika z lokalnym Firebirdem 2.0.7.

## Serwery
Obsługiwane: Firebird od 2.0 do 5.0. Lokalnie: 2.0.7 (port 3050) i 5.0 (port 3055). Zapytania o metadane nie mogą
używać funkcji nowszych niż 2.0. Oficjalnie 2.0 jest dla sterownika wersją przestarzałą, więc działanie trzeba potwierdzić testem.
Firebird 2.0 nie szyfruje transmisji.

## Połączenia
- Dodawanie, edycja, usuwanie, „Testuj połączenie”.
- Pola: nazwa, host, port, ścieżka lub alias bazy, użytkownik, hasło, rola, charset (domyślnie UTF8; także WIN1250, NONE).
- Parametry bez hasła: plik JSON w katalogu konfiguracyjnym użytkownika.
- Hasło: Windows Credential Manager albo Secret Service (Linux). Opcja „zapamiętaj hasło”.
- **Gdy magazyn sekretów jest niedostępny, hasła nie zapisujemy i pytamy o nie przy łączeniu.** Nigdy nie trafia
  jawnie na dysk ani do logów i komunikatów błędów. Usunięcie połączenia usuwa też sekret.

## Przeglądarka obiektów
- Drzewo: tabele, widoki, procedury (bez systemowych). Po rozwinięciu kolumny z typami, dla procedur parametry.
- Dwuklik na tabeli lub widoku wstawia `SELECT` do edytora. Przycisk „Odśwież”.
- Metadane czytane w osobnej, krótkiej transakcji tylko do odczytu (zmiany DDL widać po commicie).

## Edytor SQL
- Zakładki, kolorowanie składni, otwieranie i zapis plików `.sql`.
- Podpowiedzi: słowa kluczowe, nazwy obiektów, kolumny po `tabela.` i `alias.`.
- F9 lub Ctrl+Enter wykonuje zaznaczenie, a bez zaznaczenia cały tekst zakładki jako jedno polecenie.
- „Wykonaj skrypt” dzieli tekst parserem skryptów ze sterownika (obsługa `SET TERM`), nie własnym dzieleniem po `;`.
  Skrypt zatrzymuje się na pierwszym błędzie. `COMMIT` i `ROLLBACK` w skrypcie działają na bieżącej transakcji.

## Transakcje
- Jedno aktywne połączenie naraz, jedna transakcja wspólna dla wszystkich zakładek.
- Startuje przy pierwszym poleceniu (także `SELECT`). Nie ma auto-commit.
- Izolacja: read committed, record version, **no wait** (konflikt blokady daje błąd zamiast zawieszenia).
- Przyciski Commit i Rollback oraz wyraźny wskaźnik otwartej transakcji.
- Rozłączenie, zmiana połączenia lub zamknięcie okna przy otwartej transakcji: pytanie Commit / Rollback / Anuluj.
- Po błędzie polecenia transakcja zostaje otwarta. Po zerwaniu połączenia komunikat, że niezatwierdzone zmiany przepadły.

## Wyniki
- Tabela tylko do odczytu, kopiowanie zaznaczenia do schowka, `NULL` odróżniony od pustego tekstu.
- Pobieranie po 500 wierszy i przycisk „Pobierz więcej”. Commit, Rollback i nowe zapytanie zamykają kursor.
- Tekstowe BLOB-y jako tekst, binarne jako `<BLOB n B>`.
- Zapytania działają asynchronicznie z przyciskiem „Przerwij”; naraz wykonuje się jedno.
  Na serwerze starszym niż 2.5 „Przerwij” jest nieaktywne (serwer nie obsługuje anulowania).
- Panel komunikatów: liczba zmienionych wierszy, czas, błędy z serwera.

## Czego nie ma w pierwszej wersji
Inne bazy i warstwa abstrakcji pod nie, edycja danych w tabeli, eksport, podgląd źródeł procedur i widoków,
triggery, generatory, pakiety, UDF, plany zapytań, parametry w zapytaniach, historia zapytań, instalator, Firebird embedded.

## Testy
Testy automatyczne warstwy Firebirda (połączenie, metadane, transakcje, stronicowanie, skrypty) na tymczasowej bazie
na lokalnych serwerach 2.0.7 i 5.0. Hasło SYSDBA ze zmiennej środowiskowej `KANTOR_TEST_FB_PASSWORD`, nigdy w repozytorium.
UI sprawdzane ręcznie na Windows i Linux (WSL lub maszyna z pulpitem).

## Zostawione wykonawcy
Układ kodu, sposób wywołania magazynów sekretów (P/Invoke lub sprawdzona biblioteka), szczegóły wyglądu.
