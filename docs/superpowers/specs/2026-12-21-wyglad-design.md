# dbquery — odświeżenie wyglądu (2026-12-21)

## Cel
Program ma wyglądać jak dopracowane narzędzie, a nie surowy formularz, bez utraty czytelności.

## Zakres
1. Pasek narzędzi w grupach (pliki | wykonywanie | transakcja), „Wykonaj” wyróżniony, proste ikony.
2. Ciaśniejsze, spokojniejsze kontrolki: więcej miejsca na SQL i wyniki.
3. Panel boczny z delikatnym tłem, przyciski połączeń w jednym rzędzie.
4. Aktywna zakładka wyraźnie różna od pozostałych, z zachowaniem koloru połączenia.
5. Komunikaty wyglądają jak log, a w pustym miejscu na wyniki jest podpowiedź o F9.

## Poza zakresem
Ciemny motyw, zmiany układu i działania, nowe skróty, wybór motywu w ustawieniach.

## Ograniczenia
- Bez nowych pakietów i fontów ikon (Segoe nie ma na Linuksie): ikony to kształty rysowane w XAML.
- Kolory typów i zakładek oraz znacznik otwartej transakcji zostają.
- Teksty w UI po polsku, kod po angielsku.

## Podejścia
| Wariant | Zysk | Koszt |
|---|---|---|
| **Style na motywie Fluent** (wybrany) | mała zmiana, zachowanie kontrolek bez zmian | wygląd nadal w duchu Fluent |
| Inny gotowy motyw (np. z NuGet) | inny charakter od ręki | nowa zależność, ryzyko dla DataGrid i AvaloniaEdit |
| Własne szablony kontrolek | pełna kontrola | dużo XAML do utrzymania przy każdej aktualizacji Avalonii |

Użytkownik zaakceptował propozycję w wariancie pierwszym, bez ciemnego motywu.

## Zostawione wykonawcy
Dokładne odcienie, odstępy i kształty ikon. Ocena na zrzutach przed i po.
