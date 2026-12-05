// Polish plural forms: 1 wiadomość, 2-4 wiadomości, 5+ wiadomości (and 12-14 take the last one).
export type Forms = readonly [one: string, few: string, many: string]

export function plural(n: number, [one, few, many]: Forms): string {
  const whole = Math.abs(Math.trunc(n))
  if (!Number.isInteger(n)) return few // "2,5 godziny": a fraction takes the genitive singular, which the "few" slot holds for these nouns
  if (whole === 1) return one
  const last = whole % 10
  const lastTwo = whole % 100
  if (last >= 2 && last <= 4 && !(lastTwo >= 12 && lastTwo <= 14)) return few
  return many
}

// The nouns the slides count. Kept in one place so a typo cannot hide in a template.
export const N = {
  message: ['wiadomość', 'wiadomości', 'wiadomości'],
  word: ['słowo', 'słowa', 'słów'],
  day: ['dzień', 'dni', 'dni'],
  week: ['tydzień', 'tygodnie', 'tygodni'],
  hour: ['godzina', 'godziny', 'godzin'],
  minute: ['minuta', 'minuty', 'minut'],
  second: ['sekunda', 'sekundy', 'sekund'],
  person: ['osoba', 'osoby', 'osób'],
  reaction: ['reakcja', 'reakcje', 'reakcji'],
  time: ['raz', 'razy', 'razy'],
  channel: ['kanał', 'kanały', 'kanałów'],
  emote: ['emotka', 'emotki', 'emotek'],
  game: ['gra', 'gry', 'gier'],
  meme: ['mem', 'memy', 'memów'],
  question: ['pytanie', 'pytania', 'pytań'],
  seat: ['mandat', 'mandaty', 'mandatów'],
  turn: ['wymiana', 'wymiany', 'wymian'],
  reply: ['odpowiedź', 'odpowiedzi', 'odpowiedzi'],
  year: ['rok', 'lata', 'lat'],
  edit: ['edycja', 'edycje', 'edycji'],
  evening: ['wieczór', 'wieczory', 'wieczorów'],
  night: ['noc', 'noce', 'nocy'],
  sitting: ['posiadówka', 'posiadówki', 'posiadówek'],
  conversation: ['rozmowa', 'rozmowy', 'rozmów'],
  track: ['kawałek', 'kawałki', 'kawałków'],
  outage: ['drzemka', 'drzemki', 'drzemek'],
  player: ['gracz', 'gracze', 'graczy'],
  sign: ['znak', 'znaki', 'znaków'],
  form: ['odmiana', 'odmiany', 'odmian'],
  vote: ['głos', 'głosy', 'głosów'],
  mention: ['wzmianka', 'wzmianki', 'wzmianek'],
  nick: ['nick', 'nicki', 'nicków'],
  repost: ['repost', 'reposty', 'repostów'],
  attachment: ['załącznik', 'załączniki', 'załączników'],
  link: ['link', 'linki', 'linków'],
} as const satisfies Record<string, Forms>
