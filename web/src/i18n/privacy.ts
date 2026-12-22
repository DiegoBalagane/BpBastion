/**
 * Privacy policy (Polish), in step with docs/privacy.md, ADR 0038 (retention) and ADR 0039 (hosting). Text in square
 * brackets is a placeholder for the controller's data or a point that needs a lawyer. Not legal advice.
 */

export interface PolicySection {
  title: string;
  paragraphs?: readonly string[];
  items?: readonly string[];
}

export const privacyPl = {
  title: 'Polityka prywatności',
  version: (v: string) => `Wersja z ${v}`,
  draft:
    'Dokument roboczy: nie został sprawdzony przez prawnika. Fragmenty w nawiasach kwadratowych wymagają uzupełnienia.',
  link: 'Polityka prywatności',
  sections: [
    {
      title: 'Kto odpowiada za dane',
      paragraphs: [
        'Administratorem danych jest [DO UZUPEŁNIENIA: imię i nazwisko lub nazwa oraz adres administratora].',
        'Kontakt w sprawach danych: [DO UZUPEŁNIENIA: adres e-mail do kontaktu].',
        'Inspektor ochrony danych: [DO UZUPEŁNIENIA: czy wyznaczony, a jeśli tak, to kontakt].',
      ],
    },
    {
      title: 'Jakie dane przetwarzamy',
      items: [
        'Konto: adres e-mail, nazwa, którą podajesz, skrót hasła, ustawienia weryfikacji dwuetapowej.',
        'Dane o zdrowiu: ciśnienie, tętno, notatki, historia poprawek i usunięć, alerty, progi, raporty PDF.',
        'Ustawienia i przypomnienia: strefa czasowa, godziny pomiarów, informacje o wysłanych przypomnieniach.',
        'Zgody: wersja treści oraz czas udzielenia i wycofania.',
        'Dane techniczne: sesje logowania, adres IP (do ograniczania liczby prób i w dziennikach serwera WWW), dzienniki aplikacji z identyfikatorami, bez wartości pomiarów i adresów e-mail.',
      ],
    },
    {
      title: 'Po co i na jakiej podstawie',
      items: [
        'Prowadzenie konta i dostarczenie usługi: art. 6 ust. 1 lit. b RODO.',
        'Dane o zdrowiu (dziennik, analizy, alerty, raporty, przypomnienia): Twoja wyraźna zgoda, art. 9 ust. 2 lit. a RODO.',
        'Bezpieczeństwo i ochrona przed nadużyciami: nasz uzasadniony interes, art. 6 ust. 1 lit. f RODO.',
        '[DO WERYFIKACJI PRZEZ PRAWNIKA: dobór podstaw prawnych.]',
      ],
      paragraphs: [
        'Podanie danych jest dobrowolne. Bez zgody na dane o zdrowiu nie można prowadzić dziennika.',
      ],
    },
    {
      title: 'Automatyczna analiza',
      paragraphs: [
        'Aplikacja automatycznie porównuje pomiary z progami i z Twoimi wcześniejszymi wynikami (także metodami uczenia maszynowego) i może wysłać alert. To informacja, nie diagnoza. Nie podejmujemy na tej podstawie decyzji wywołujących wobec Ciebie skutki prawne. Aplikacja nie jest wyrobem medycznym.',
      ],
    },
    {
      title: 'Komu przekazujemy dane i gdzie są',
      paragraphs: [
        'Wersja demonstracyjna działa na prywatnym komputerze autora, udostępniana przez Tailscale Funnel tylko na czas pokazu. Przeznaczona jest wyłącznie na dane przykładowe: nie wpisuj w niej prawdziwych pomiarów.',
        'Dla stałej wersji planowani są poniżsi dostawcy. [DO POTWIERDZENIA przed przyjęciem użytkowników: lista, lokalizacje i umowy powierzenia.]',
      ],
      items: [
        'OVHcloud: serwer z bazą danych i plikami, Unia Europejska [lokalizacja do potwierdzenia].',
        'Brevo: wysyłka e-maili. Alerty i raporty PDF zawierają dane o zdrowiu [lokalizacja do potwierdzenia].',
        'Backblaze B2: kopie zapasowe zaszyfrowane przed wysłaniem, region UE [do potwierdzenia].',
        'Twój dostawca poczty: otrzymuje wiadomości, które do Ciebie wysyłamy.',
        'Przekazywanie poza Europejski Obszar Gospodarczy (dostawcy ze Stanów Zjednoczonych): [DO OCENY PRZEZ PRAWNIKA].',
      ],
    },
    {
      title: 'Jak długo przechowujemy',
      items: [
        'Konto, pomiary, ich poprawki, alerty, ustawienia i zapisy zgód: do usunięcia konta.',
        'Raporty PDF i informacja o nich: 90 dni od przygotowania.',
        'Informacje o wysłanych przypomnieniach: 30 dni.',
        'Kopie zapasowe w stałej wersji: do 30 dni. Przez ten czas mogą w nich zostać dane usuniętego konta; po odtworzeniu kopii usuwamy je ponownie.',
        'Dzienniki techniczne: nadpisywane po osiągnięciu limitu rozmiaru, nie po czasie [DO UZUPEŁNIENIA: maksymalny okres przechowywania].',
        'E-maile, które już do Ciebie wysłaliśmy, zostają w Twojej skrzynce.',
      ],
    },
    {
      title: 'Twoje prawa',
      items: [
        'Dostęp i przenoszenie danych: Ustawienia, „Pobierz dane (JSON)”.',
        'Poprawianie: możesz edytować pomiary i ustawienia.',
        'Usunięcie: Ustawienia, „Usuń konto”. Kasuje wszystkie Twoje dane z aplikacji.',
        'Wycofanie zgody: Ustawienia, „Zgoda na dane o zdrowiu”. Od tej chwili nie zapisujemy ani nie analizujemy Twoich pomiarów i nie wysyłamy alertów ani przypomnień. Dane pozostają przechowywane, dopóki nie usuniesz konta. Wycofanie nie zmienia legalności wcześniejszego przetwarzania.',
        'Ograniczenie przetwarzania i sprzeciw: napisz na adres kontaktowy.',
        'Skarga do Prezesa Urzędu Ochrony Danych Osobowych (uodo.gov.pl).',
      ],
    },
    {
      title: 'Pliki cookie i pamięć przeglądarki',
      paragraphs: [
        'Używamy jednego niezbędnego pliku cookie, który utrzymuje sesję po zalogowaniu, oraz pamięci przeglądarki na wybrany motyw. Nie używamy analityki ani reklam.',
      ],
    },
    {
      title: 'Wiek i zmiany',
      paragraphs: [
        'Minimalny wiek użytkownika: [DO UZUPEŁNIENIA].',
        'Gdy zmienimy cele, zakres danych lub odbiorców, poprosimy o ponowną zgodę.',
      ],
    },
  ] as readonly PolicySection[],
} as const;

export const consentPl = {
  checkbox:
    'Wyrażam zgodę na przetwarzanie moich danych o zdrowiu (ciśnienie, tętno, notatki, wyniki analiz i raporty), aby prowadzić dziennik, wykrywać odchylenia, przygotowywać raporty i wysyłać powiadomienia. Zgodę mogę wycofać w każdej chwili w ustawieniach.',
  required: 'Bez tej zgody nie możemy prowadzić dziennika pomiarów.',
  readPolicy: 'Przed wyrażeniem zgody przeczytaj:',
  gateTitle: 'Zgoda na przetwarzanie danych o zdrowiu',
  gateLead:
    'Pomiary ciśnienia to dane o zdrowiu. Możemy je zapisywać i analizować tylko za Twoją wyraźną zgodą. Do czasu jej udzielenia możesz pobrać swoje dane albo usunąć konto.',
  gateSubmit: 'Wyrażam zgodę',
  saving: 'Zapisywanie…',
  loadFailed: 'Nie udało się sprawdzić zgody.',
  sectionTitle: 'Zgoda na dane o zdrowiu',
  granted: (when: string) => `Zgoda udzielona ${when}.`,
  withdraw: 'Wycofaj zgodę…',
  dialogTitle: 'Wycofać zgodę?',
  dialogBody:
    'Przestaniemy zapisywać i analizować Twoje pomiary oraz wysyłać alerty i przypomnienia, a widoki z pomiarami będą niedostępne. Dane nie zostaną skasowane: aby je usunąć, usuń konto. Zgodę możesz udzielić ponownie.',
  confirmWithdraw: 'Wycofaj zgodę',
  withdrawing: 'Wycofywanie…',
  withdrawn: 'Zgoda została wycofana.',
} as const;
