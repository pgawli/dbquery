# dbquery

Desktopowy klient SQL dla Firebirda 2.0–5.0 (Windows i Linux): zapisane połączenia, drzewo tabel, widoków
i procedur, edytor SQL z podpowiedziami, wyniki w tabeli, ręczny Commit i Rollback.

## Uruchomienie

Wymaga .NET 10 SDK.

    dotnet run --project src/DbQuery

Samodzielne wydanie (nie wymaga .NET na docelowym komputerze):

    dotnet publish src/DbQuery -c Release -r win-x64 --self-contained
    dotnet publish src/DbQuery -c Release -r linux-x64 --self-contained

## Skróty

| Skrót | Działanie |
|---|---|
| F9, Ctrl+Enter | wykonaj zaznaczenie, a bez zaznaczenia całą zakładkę jako jedno polecenie |
| Ctrl+Spacja, `.` | podpowiedzi |
| Ctrl+S | zapisz zakładkę |
| Ctrl+C (w wynikach) | kopiuj zaznaczone wiersze |

Skrypty z wieloma poleceniami i `SET TERM` uruchamia przycisk **Wykonaj skrypt**.

## Hasła

Trafiają do Windows Credential Manager, a na Linuksie do Secret Service przez `secret-tool`
(pakiet `libsecret-tools` w Debianie i Ubuntu). Bez niego hasło nie jest zapisywane i program pyta o nie
przy łączeniu. Plik `connections.json` (w katalogu konfiguracyjnym użytkownika) haseł nie zawiera.

## Ograniczenia

- Firebird 2.0 nie szyfruje transmisji i nie pozwala przerwać zapytania (przycisk **Przerwij** jest nieaktywny).
- Wyniki są tylko do odczytu.
- Po DDL (np. `create table`) trzeba zrobić Commit, zanim nowy obiekt będzie można wypełnić danymi.

## Testy

    dotnet test

Potrzebują serwerów Firebird na portach 3050 (2.x) i 3055 (5.x) oraz zmiennej `KANTOR_TEST_FB_PASSWORD`
(hasło SYSDBA). Tworzą i usuwają tymczasowe bazy w `%ProgramData%\dbquery-tests`.
`DBQUERY_TEST_HOST` i `DBQUERY_TEST_DIR` wskazują serwer na innej maszynie i katalog na nim.
Testy działają po kolei: równoległe tworzenie i usuwanie baz potrafiło wywrócić serwer 2.0.7.
