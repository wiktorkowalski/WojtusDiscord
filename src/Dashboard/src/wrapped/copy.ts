// Polish names and one-liners for every label the API sends as a key. Voice: Wojtuś the bot,
// first person, a light roast: fact, jab at the habit, warm landing. No gendered past tense
// about the viewer (present tense and noun phrases only); titles are nouns.
import { N, plural } from './plural'
import type {
  WrappedArchetype,
  WrappedBondKind,
  WrappedDeviceLabel,
  WrappedDiacriticsLabel,
  WrappedEpoch,
  WrappedLoyalty,
  WrappedRarity,
  WrappedRecordKind,
  WrappedRhythmLabel,
  WrappedTrait,
  WrappedVerdict,
} from './types'

interface Line {
  title: string
  line: string
}

export const RHYTHM: Record<WrappedRhythmLabel, Line> = {
  work: { title: 'Etatowiec', line: 'Najwięcej piszesz w godzinach pracy. Szef nie patrzy. Ja patrzę.' },
  night: { title: 'Nocny Marek', line: 'Normalni ludzie wtedy śpią. Ty wtedy tworzysz.' },
  weekend: { title: 'Weekendowy Wojownik', line: 'W tygodniu cisza, w weekend klawiatura płonie.' },
  evening: { title: 'Wieczorny Dyżur', line: 'Po robocie prosto na serwer. Kolacja może poczekać.' },
  everywhere: { title: 'Tryb Całodobowy', line: 'Nie masz godzin szczytu. Jak Żabka: otwarte zawsze.' },
}

export const SERVER_RHYTHM: Record<WrappedRhythmLabel, Line> = {
  work: { title: 'Serwer na etacie', line: 'Najgłośniej jest w godzinach pracy. Polska gospodarka pozdrawia.' },
  night: { title: 'Serwer nocnych marków', line: 'Prawdziwe życie zaczyna się tu po północy.' },
  weekend: { title: 'Serwer weekendowy', line: 'W tygodniu udajecie dorosłych. W weekend już nie.' },
  evening: { title: 'Prime time: wieczór', line: 'Po robocie wszyscy lądują tutaj. Miło.' },
  everywhere: { title: 'Serwer całodobowy', line: 'Ktoś tu zawsze nie śpi.' },
}

export const ARCHETYPE: Record<WrappedArchetype, Line> = {
  essayist: { title: 'Eseista', line: 'Ściany tekstu to twoja specjalność. Ktoś to czyta. Na pewno ja.' },
  machineGun: { title: 'Karabin Maszynowy', line: 'Jedna myśl, pięć wiadomości. Enter to twój znak interpunkcyjny.' },
  telegraphist: { title: 'Telegrafista', line: 'Krótko. Zwięźle. Stop.' },
  sniper: { title: 'Snajper', line: 'Jedna wiadomość, celnie, i po robocie.' },
  narrator: { title: 'Narrator', line: 'Równo, spokojnie i do rzeczy. Podejrzanie normalnie.' },
}

export const TRAIT: Record<WrappedTrait, string> = {
  endDot: 'Kropka na końcu wiadomości. Zawsze. Trochę to niepokoi.',
  ellipsis: 'Wielokropek... to twój znak firmowy...',
  capsLock: 'CAPS LOCK TO NIE KRZYK, TO STYL ŻYCIA.',
  stretch: 'Rozciąąąągasz słowa, jakby płacili od litery.',
  noPunctuation: 'interpunkcja to dla ciebie luźna sugestia',
  exclamation: 'Wykrzykniki! Wszędzie! Zawsze!',
}

export const FACTION: Record<string, Line> = {
  xD: { title: 'xD', line: 'Klasyka gatunku. Małe x, duże D, zero wstydu.' },
  XD: { title: 'XD', line: 'Pełna moc. Capsem, bo śmiech ma być słyszalny.' },
  xd: { title: 'xd', line: 'Śmiech bez wysiłku. Kciuk nawet nie drgnął do shifta.' },
  Xd: { title: 'Xd', line: 'Autokorekta wybrała za ciebie i tak już zostało.' },
  haha: { title: 'haha', line: 'Śmiejesz się jak człowiek, nie jak emotka. Rzadkość.' },
  lol: { title: 'lol', line: 'Rok 2009 dzwonił. Pozdrawia.' },
  beka: { title: 'beka', line: 'Beka to stan umysłu.' },
  emoji: { title: 'emoji', line: 'Po co słowa, skoro jest 😂.' },
  emoticon: { title: ':D', line: 'Oldschool z dwukropka i litery. Szanuję.' },
}

// One colour per laugh faction, for the hemicycle (drawn on a dark field).
export const FACTION_COLOR: Record<string, string> = {
  xD: '#f7c61b',
  XD: '#ff6a2b',
  xd: '#79e2b4',
  Xd: '#b7a3ff',
  haha: '#e2318d',
  lol: '#5b8cff',
  beka: '#fff8ea',
  emoji: '#ff9ec7',
  emoticon: '#8a84a3',
}

export function factionName(key: string): string {
  return FACTION[key]?.title ?? key
}

export const DIACRITICS: Record<WrappedDiacriticsLabel, Line> = {
  guardian: { title: 'Strażnik Ogonków', line: 'ą, ę, ś, ć: wszystko na miejscu. Polonistka płacze ze wzruszenia.' },
  sometimes: { title: 'Ogonki od Święta', line: 'Raz są, raz nie ma. Zależy od nastroju i klawiatury.' },
  rarely: { title: 'Ogonki na Diecie', line: 'Polskie znaki widujesz głównie w cudzych wiadomościach.' },
  nokia: { title: 'Nokia 3310', line: 'Piszesz, jakby SMS z ogonkami dalej kosztował trzy razy więcej.' },
}

export const LOYALTY: Record<WrappedLoyalty, Line> = {
  monogamy: { title: 'Monogamia', line: 'Jedna gra i długo, długo nic.' },
  hopper: { title: 'Skoczek', line: 'Co tydzień nowa miłość. Biblioteka Steam bije brawo.' },
  collector: { title: 'Kolekcja Stałych', line: 'Kilka sprawdzonych tytułów i jesteś w domu.' },
}

export const DEVICE: Record<WrappedDeviceLabel, Line> = {
  phone: { title: 'Kciuki ze Stali', line: 'Głównie z telefonu.' },
  desktop: { title: 'Stacjonarka', line: 'Głównie z komputera. Fotel pamięta wszystko.' },
  both: { title: 'Dwa Ekrany', line: 'Komputer i telefon naraz. Przed sobą nie uciekniesz.' },
  browser: { title: 'Karta w Przeglądarce', line: 'Discord w zakładce, między mailem a kotami.' },
}

export function verdictLine(verdict: WrappedVerdict, year: number | null, personal: boolean): Line | null {
  switch (verdict) {
    case 'record':
      return {
        title: 'Rekordowy rok',
        line: personal
          ? `Tyle jeszcze u ciebie nie było. Poprzedni rekord: ${year ?? '?'}.`
          : `Tak głośno tu jeszcze nie było. Poprzedni rekord: ${year ?? '?'}.`,
      }
    case 'bestSince':
      return { title: `Najlepszy rok od ${year ?? '?'}`, line: personal ? 'Forma wraca. Widzę to.' : 'Serwer odżył. Widzę to.' }
    case 'debut':
      return { title: 'Debiut', line: 'Pierwszy sezon i od razu w protokole.' }
    case 'peak':
      return {
        title: `Złoty rok: ${year ?? '?'}`,
        line: personal ? 'Wtedy klawiatura dymiła najmocniej.' : 'Wtedy działo się najwięcej. Reszta lat dalej goni ten wynik.',
      }
    default:
      return null
  }
}

export const EPOCH: Record<WrappedEpoch, string> = {
  origins: 'początki',
  drought: 'susza',
  golden: 'złota era',
  revival: 'odrodzenie',
  hangover: 'kac',
  era: '',
}

interface RecordCopy {
  title: string
  unit: (n: number) => string
}

export const RECORD: Record<WrappedRecordKind, RecordCopy> = {
  hour: { title: 'Rekord godziny', unit: (n) => `${plural(n, N.message)} w 60 minut` },
  day: { title: 'Rekord dnia', unit: (n) => `${plural(n, N.message)} jednego dnia` },
  turnout: { title: 'Frekwencja', unit: (n) => `${plural(n, N.person)} jednego dnia` },
  streak: { title: 'Seria', unit: (n) => `${plural(n, N.day)} z rzędu` },
  reactors: { title: 'Owacja', unit: (n) => `${plural(n, N.person)} pod jedną wiadomością` },
  season: { title: 'Sezon życia', unit: (n) => `${plural(n, N.message)} jednej osoby w rok` },
  flood: { title: 'Potop', unit: (n) => `${plural(n, N.message)} jednej osoby w dzień` },
}

export const BOND: Record<WrappedBondKind, string> = {
  chat: 'rozmowy',
  replies: 'odpowiedzi',
  reactions: 'reakcje',
  voice: 'głosowy',
}

export const RARITY: Record<WrappedRarity, string> = {
  legendary: 'legendarna',
  epic: 'epicka',
  rare: 'rzadka',
  common: 'bilet',
}
