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

Prawy przycisk na tabeli lub widoku wstawia do edytora skrypt `SELECT`, `INSERT`, `UPDATE` albo `DELETE`.
Dla procedury można wstawić wywołanie przez `SELECT` (gdy coś zwraca) albo `EXECUTE PROCEDURE`.
Znaczniki `:KOLUMNA` i `:PARAMETR` trzeba przed wykonaniem zastąpić wartościami.

Skrypty z wieloma poleceniami i `SET TERM` uruchamia przycisk **Wykonaj skrypt** (zaznaczenie albo całość).

## Typ połączenia i kolor

Połączeniu można nadać typ (Development, Staging, Production) i kolor zakładek. Bez wybranego koloru obowiązuje
kolor typu: zielony, pomarańczowy, czerwony. Po połączeniu typ widać na pasku narzędzi i w tytule okna.

## Hasła

Trafiają do Windows Credential Manager, a na Linuksie do Secret Service przez `secret-tool`
(pakiet `libsecret-tools` w Debianie i Ubuntu). Bez niego hasło nie jest zapisywane i program pyta o nie
przy łączeniu. Opcja **Pytaj o hasło przy każdym połączeniu** wyłącza zapisywanie dla wybranej bazy.
Plik `connections.json` (w katalogu konfiguracyjnym użytkownika) haseł nie zawiera.

## Ograniczenia

- Firebird 2.0 nie szyfruje transmisji i nie pozwala przerwać zapytania (przycisk **Przerwij** jest nieaktywny).
- Wyniki są tylko do odczytu.
- Skrypt z `SAVEPOINT` jest odrzucany w całości; to polecenie wykonuj pojedynczo (F9).
- Po DDL (np. `create table`) trzeba zrobić Commit, zanim nowy obiekt będzie można wypełnić danymi.

## Testy

    dotnet test

Potrzebują serwera Firebird 5 na porcie 3055 oraz zmiennej `KANTOR_TEST_FB_PASSWORD`
(hasło SYSDBA). Tworzą i usuwają tymczasowe bazy w `%ProgramData%\dbquery-tests`.
`DBQUERY_TEST_HOST` i `DBQUERY_TEST_DIR` wskazują serwer na innej maszynie i katalog na nim.
Testy na Firebirdzie 2.x (port 3050) są domyślnie pomijane i włącza je `DBQUERY_TEST_FB2=1`.
**Uwaga:** dwukrotnie wywróciły lokalny serwer 2.0.7, więc nie włączaj tego na serwerze, z którego ktoś korzysta.
