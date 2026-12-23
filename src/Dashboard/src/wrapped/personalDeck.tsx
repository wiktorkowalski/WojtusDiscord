// The personal story: DTO in, ordered slides out. A section the API left null (or a list it
// left empty) simply has no slide, so every threshold stays on the server.
// Acts: intro (ink) -> liczby (cobalt) -> słowa (magenta, tang) -> ludzie (mint, lilac)
// -> po godzinach (sun, tang) -> finał (black and gold). Quiz slides are always violet.
import { AwardCard } from './AwardCard'
import type { CardStat } from './AwardCard'
import { Columns, Gauge, Heat, Orbit, Split } from './charts'
import { ARCHETYPE, BOND, DEVICE, DIACRITICS, FACTION, LOYALTY, RECORD, RHYTHM, TRAIT, factionName, verdictLine } from './copy'
import { asOf, channelByName, channelLabel, compact, era, growth, inPeriod, periodName, sinceNote, spec, tadeusz } from './deckShared'
import {
  MONTHS,
  MONTHS_SHORT,
  WEEKDAYS,
  clip,
  count,
  dec,
  earlierYear,
  duration,
  flattering,
  hourLabel,
  hours,
  hoursValue,
  inMessages,
  localDay,
  localTime,
  nf,
  pct,
  seconds,
  shuffled,
  usd,
  utcDay,
  utcMonthYear,
  utcYear,
} from './format'
import { GuildIcon, OutroActions, QuizScore } from './Outro'
import { Av, Avatars, Big, Chip, Emote, Facts, Kicker, MemeImage, NewBadge, Person, QuoteCard, RankChip, Rows, Since, Typing } from './parts'
import type { Fact } from './parts'
import { N, plural } from './plural'
import { Quiz } from './Quiz'
import { Receipt } from './Receipt'
import type { ReceiptLine } from './Receipt'
import type { SlideSpec } from './story'
import type { WrappedPersonal } from './types'

type MaybeFact = Fact | null | false | undefined

// Who else can open the story its owner is looking at: nobody, or the admins of the server too.
// Null = not the owner's own view, or Wrapped is still a preview: the cover says nothing.
export type StoryPrivacy = 'owner' | 'admins' | null

function cover(d: WrappedPersonal, privacy: StoryPrivacy): SlideSpec {
  const all = d.period.year === null
  const since = earlierYear(d.tenure.firstMessageUtc, d.tenure.joinedAtUtc)
  const stamp = asOf(d.period)
  return spec(
    'cover',
    'intro',
    'ink',
    7,
    <>
      <div className="wr-cover-mark">
        <GuildIcon guild={d.guild} />
        {d.guild.name} · Wojtuś Wrapped
      </div>
      <div className="wr-grow" />
      <div className={`wr-cover-year${all ? ' is-word' : ''}`}>{all ? 'Kronika' : d.period.year}</div>
      <h2 className="wr-h is-xl">Hej, {d.member.name}.</h2>
      <p className="wr-unit">
        {all ? `Wszystko, co mam o tobie od ${since ?? 'początku'}. Usiądź wygodnie.` : 'Patrzyłem cały rok. Mam notatki.'}
      </p>
      <div className="wr-chips">
        {since !== null && <Chip>z nami od {since}</Chip>}
        {stamp !== null && <Chip>{stamp}</Chip>}
        {privacy !== null && <Chip>{privacy === 'owner' ? 'widzisz to tylko ty' : 'widzisz to ty i admin'}</Chip>}
      </div>
      <div className="wr-grow" />
      <Typing text="stuknij, żeby iść dalej · przytrzymaj, żeby zatrzymać" />
    </>,
  )
}

function tenure(d: WrappedPersonal, act: 'intro' | 'finale'): SlideSpec | null {
  const t = d.tenure
  const firstYear = utcYear(t.firstMessageUtc)
  if (t.firstMessage === null && firstYear === null && t.cohort.length === 0) return null
  const ranked = flattering(t.tenureRank, t.tenureOf)
  const accountYear = utcYear(t.accountCreatedUtc)
  return spec(
    'tenure',
    act,
    'ice',
    10,
    <>
      <Kicker>Dawno, dawno temu</Kicker>
      <h2 className="wr-h">{t.firstMessage ? 'Tak to się zaczęło.' : `Z nami od ${firstYear ?? t.cohortYear}.`}</h2>
      <div className="wr-air" />
      {t.firstMessage && <QuoteCard quote={t.firstMessage} guildId={d.guild.id} channels={d.channels} withYear />}
      {t.firstMessage && <p className="wr-p">Pierwsze słowa na serwerze. Każda legenda ma swój skromny początek.</p>}
      {!t.firstMessage && firstYear !== null && (
        <p className="wr-p">
          Pierwsza wiadomość: {utcDay(t.firstMessageUtc, true)}. Nie zacytuję: obrazek, link albo coś, co lepiej zostawić w archiwum.
        </p>
      )}
      <div className="wr-grow" />
      {t.cohort.length > 0 && (
        <div>
          <p className="wr-note" style={{ marginBottom: '0.5em' }}>
            Rocznik {t.cohortYear}, czyli razem z tobą zaczynali:
          </p>
          <Avatars members={t.cohort} size="2.1em" />
        </div>
      )}
      <Facts
        items={[
          firstYear !== null && { value: String(firstYear), label: 'pierwsza wiadomość' },
          ranked && { value: `${t.tenureRank}. z ${t.tenureOf}`, label: 'w kolejce stażu' },
          accountYear !== null && { value: String(accountYear), label: 'konto na Discordzie' },
        ]}
        max={3}
        three
      />
    </>,
  )
}

function volume(d: WrappedPersonal): SlideSpec | null {
  const v = d.volume
  if (v === null) return null
  const up = growth(v.messages, v.previousMessages)
  const ranked = flattering(v.rank, v.authors)
  return spec(
    'volume',
    'numbers',
    'cobalt',
    9,
    <>
      <Kicker>Wiadomości · {periodName(d.period)}</Kicker>
      <div className="wr-air" />
      <Big value={v.messages} />
      <p className="wr-unit">
        {plural(v.messages, N.message)} {inPeriod(d.period)}
      </p>
      {(ranked || up !== null) && (
        <div className="wr-chips">
          <RankChip rank={v.rank} of={v.authors} />
          {up !== null && <Chip>{up}</Chip>}
        </div>
      )}
      <p className="wr-p">{tadeusz(v.words, false)}</p>
      <div className="wr-grow" />
      <Facts
        items={[
          { value: nf(v.activeDays), label: `${plural(v.activeDays, N.day)} z wiadomością` },
          v.shareOfServer >= 0.01 && { value: pct(v.shareOfServer), label: 'całego serwera to ty' },
          v.replies > 0 && { value: nf(v.replies), label: `${plural(v.replies, N.reply)} komuś` },
          v.questions > 0 && { value: nf(v.questions), label: `${plural(v.questions, N.time)} kończysz pytajnikiem` },
          v.attachments > 0 && { value: nf(v.attachments), label: `${plural(v.attachments, N.message)} z załącznikiem` },
          v.links > 0 && { value: nf(v.links), label: `${plural(v.links, N.message)} z linkiem` },
        ]}
      />
    </>,
  )
}

function history(d: WrappedPersonal): SlideSpec | null {
  const h = d.history
  if (h === null) return null
  const active = h.years.filter((y) => y.messages > 0)
  if (active.length < 2 && h.verdict !== 'debut') return null
  const verdict = verdictLine(h.verdict, h.verdictYear, true)
  const current = d.period.year
  const top = Math.max(...h.years.map((y) => y.messages))
  const peak = current !== null ? h.years.findIndex((y) => y.year === current) : h.years.findIndex((y) => y.messages === top)
  return spec(
    'history',
    'numbers',
    'ice',
    9,
    <>
      <Kicker>Twoje lata na serwerze</Kicker>
      <h2 className="wr-h">{verdict?.title ?? 'Rok po roku.'}</h2>
      <Columns
        values={h.years.map((y) => y.messages)}
        labels={h.years.map((y) => `’${String(y.year).slice(-2)}`)}
        peak={peak >= 0 ? peak : null}
        peakLabel={peak >= 0 ? nf(h.years[peak].messages) : undefined}
        tall
      />
      {verdict && <p className="wr-p">{verdict.line}</p>}
      <div className="wr-grow" />
      <Facts
        items={[
          { value: nf(h.allTimeMessages), label: `${plural(h.allTimeMessages, N.message)} od początku` },
          flattering(h.allTimeRank, 12) && { value: `${h.allTimeRank}. miejsce`, label: 'w historii serwera' },
          { value: String(active.length), label: `${plural(active.length, N.year)} z twoimi wiadomościami` },
        ]}
        max={3}
        three
      />
    </>,
  )
}

function months(d: WrappedPersonal): SlideSpec | null {
  const m = d.months
  if (m === null) return null
  const best = m.bestMonth !== null ? m.bestMonth - 1 : null
  return spec(
    'months',
    'numbers',
    'cobalt',
    9,
    <>
      <Kicker>Rok miesiąc po miesiącu</Kicker>
      <h2 className="wr-h">{best !== null ? `${cap(MONTHS[best])} był twój.` : 'Twój rok miesiąc po miesiącu.'}</h2>
      <Columns
        values={m.counts}
        outline={m.serverCounts}
        labels={[...MONTHS_SHORT]}
        peak={best}
        peakLabel={best !== null ? nf(m.counts[best]) : undefined}
        tall
      />
      {best !== null && (
        <p className="wr-p">
          {m.bestMonthShare >= 0.25
            ? `${pct(m.bestMonthShare)} wszystkiego, co wtedy padło na serwerze, to ty. Reszta próbowała dojść do głosu.`
            : m.bestMonthShare >= 0.08
              ? `${pct(m.bestMonthShare)} wszystkiego, co wtedy padło na serwerze, to ty. Solidny wkład w hałas.`
              : 'Wtedy klawiatura miała najwięcej roboty.'}
        </p>
      )}
      <p className="wr-note">Przerywana linia: cały serwer, w swojej skali.</p>
      <div className="wr-grow" />
      <Facts
        items={[
          m.busiestDayLocal !== null && {
            value: nf(m.busiestDayCount),
            label: `rekord dnia: ${localDay(m.busiestDayLocal)}`,
          },
          best !== null && { value: nf(m.counts[best]), label: `${plural(m.counts[best], N.message)}: ${MONTHS[best]}` },
        ]}
      />
    </>,
  )
}

// "everywhere" with too few hours on the clock to call it round-the-clock.
const FREELANCE = { title: 'Wolny Strzelec', line: 'Żadnej rutyny, żadnego grafiku. Wpadasz, kiedy chcesz, i dobrze.' }

const BUCKET_PHRASE = {
  work: 'w godzinach pracy',
  night: 'po północy',
  weekend: 'w weekendy',
  evening: 'wieczorami',
  everywhere: '',
} as const

function rhythm(d: WrappedPersonal): SlideSpec | null {
  const r = d.rhythm
  if (r === null) return null
  // "everywhere": no part of the week stands out, and labelShare is the share of the day's 24
  // hours with at least one message. Only a full clock is worth a boast.
  const hoursOfDay = Math.min(24, Math.round(r.labelShare * 24))
  const roundTheClock = r.label === 'everywhere' && hoursOfDay >= 16
  const copy = r.label === 'everywhere' && !roundTheClock ? FREELANCE : RHYTHM[r.label]
  return spec(
    'rhythm',
    'numbers',
    'ink',
    9,
    <>
      <Kicker>Kiedy piszesz</Kicker>
      <h2 className="wr-h">
        {r.label !== 'everywhere'
          ? `${pct(r.labelShare)} twoich wiadomości powstaje ${BUCKET_PHRASE[r.label]}.`
          : hoursOfDay >= 24
            ? 'Piszesz o każdej godzinie doby.'
            : roundTheClock
              ? `Piszesz o ${hoursOfDay} z 24 godzin doby.`
              : 'Piszesz bez stałych godzin.'}
      </h2>
      <div className="wr-air" />
      <Heat cells={r.heatmap} />
      <div className="wr-chips">
        <Chip tone="solid">{copy.title}</Chip>
        {r.label !== 'everywhere' && r.labelLift >= 1.25 && <Chip>{dec(r.labelLift)}× częściej niż serwer</Chip>}
      </div>
      <p className="wr-p">{copy.line}</p>
      <div className="wr-grow" />
      <Facts
        items={[
          { value: hourLabel(r.peakHour), label: 'godzina szczytu' },
          { value: WEEKDAYS[r.peakWeekday] ?? '', label: 'ulubiony dzień tygodnia' },
          r.latestNightLocal !== null && {
            value: localTime(r.latestNightLocal),
            label: `najpóźniej w nocy: ${localDay(r.latestNightLocal, d.period.year === null)}`,
          },
          r.nightShare >= 0.03 && { value: pct(r.nightShare), label: 'wiadomości między północą a piątą' },
        ]}
        max={4}
      />
    </>,
  )
}

function streak(d: WrappedPersonal): SlideSpec | null {
  const s = d.streak
  const records = d.records
  const m = d.milestones
  if (s === null && records.length === 0 && m === null) return null

  const lastReached = m !== null && m.reached.length > 0 ? m.reached[m.reached.length - 1] : null
  const heroIsStreak = s !== null && s.longestStreakDays >= 3
  const jab =
    s === null
      ? null
      : s.longestStreakDays >= 30
        ? 'Miesiąc bez dnia wolnego. Nawet ja mam przerwy techniczne.'
        : s.longestStreakDays >= 7
          ? 'Tydzień w tydzień. To już nawyk, nie przypadek.'
          : heroIsStreak
            ? 'Krótka seria, ale własna.'
            : 'Wpadasz, kiedy masz coś do powiedzenia. Jakość, nie ilość.'

  return spec(
    'streak',
    'numbers',
    'sun',
    10,
    <>
      <Kicker>Serie i rekordy</Kicker>
      <div className="wr-air" />
      {s !== null && <Big value={heroIsStreak ? s.longestStreakDays : s.activeDays} />}
      {s !== null && (
        <p className="wr-unit">
          {heroIsStreak
            ? `${plural(s.longestStreakDays, N.day)} z rzędu bez dnia przerwy`
            : `${plural(s.activeDays, N.day)} z twoją wiadomością`}
        </p>
      )}
      {s !== null && heroIsStreak && s.streakStartLocal !== null && s.streakEndLocal !== null && (
        <p className="wr-note">
          od {localDay(s.streakStartLocal, d.period.year === null)} do {localDay(s.streakEndLocal, d.period.year === null)}
        </p>
      )}
      {jab !== null && <p className="wr-p">{jab}</p>}
      {records.length > 0 && (
        <div>
          {records.slice(0, 3).map((record) => (
            <div key={record.kind} className="wr-record">
              <b>{nf(record.value)}</b>
              <span>
                {RECORD[record.kind].title}
                {record.isNew && <NewBadge />}
              </span>
              <small>
                {RECORD[record.kind].unit(record.value)}
                {record.local !== null && ` · ${localDay(record.local, !record.isNew)}`}
              </small>
            </div>
          ))}
        </div>
      )}
      <div className="wr-grow" />
      <Facts
        items={[
          s !== null && s.weeks > 1 && { value: `${s.activeWeeks} z ${s.weeks}`, label: 'tygodni z twoją wiadomością' },
          s !== null &&
            s.comebackGapDays !== null &&
            s.comebackLocal !== null && {
              value: localDay(s.comebackLocal, d.period.year === null),
              label: `wielki powrót po ${nf(s.comebackGapDays)} dniach. Serwer odetchnął.`,
            },
          lastReached !== null && {
            value: `${nf(lastReached.number)}.`,
            label: `wiadomość w karierze: ${utcDay(lastReached.atUtc, d.period.year === null)}`,
          },
          m !== null && !d.period.isComplete && {
            value: nf(m.next),
            label: m.nextEstimateUtc !== null ? `następny próg, prognoza: ${utcMonthYear(m.nextEstimateUtc)}` : 'następny próg do zdobycia',
          },
        ]}
        max={4}
      />
    </>,
  )
}

function channels(d: WrappedPersonal): SlideSpec | null {
  const list = d.channels
  if (list.length === 0) return null
  const top = list[0]
  // The quiz reveal has less room: five bars push the sentence under them off the slide.
  const rows = (take: number) => (
    <Rows
      items={list.slice(0, take).map((channel, i) => ({
        key: channel.id,
        label: channelLabel(channel),
        value: channel.messages,
        text: pct(channel.share),
        accent: i === 0,
      }))}
    />
  )
  const landlord = (
    <p className="wr-p">
      {top.shareOfChannel >= 0.35
        ? `${pct(top.shareOfChannel)} wszystkiego, co pada na ${channelLabel(top)}, to ty. W zasadzie twój kanał, reszta tam bywa.`
        : `${pct(top.share)} twoich wiadomości ląduje na ${channelLabel(top)}. Dom to dom.`}
    </p>
  )

  if (list.length >= 4 && top.messages > list[1].messages) {
    const options = shuffled(list.slice(0, 4), `${d.member.id}:${d.period.key}:channels`)
    return spec(
      'channels',
      'numbers',
      'quiz',
      0,
      <>
        <Kicker>Quiz · kanały</Kicker>
        <Quiz
          id="channels"
          question="Zgadnij: na którym kanale piszesz najwięcej?"
          options={options.map((channel) => ({ key: channel.id, label: channelLabel(channel) }))}
          answer={options.findIndex((channel) => channel.id === top.id)}
          right="Trafione. Znasz się jak zły szeląg."
          wrong={`Pudło. To ${channelLabel(top)}. Spokojnie, mało kto zna samego siebie.`}
        >
          {rows(3)}
          {landlord}
        </Quiz>
      </>,
    )
  }

  return spec(
    'channels',
    'numbers',
    'cobalt',
    8,
    <>
      <Kicker>Twoje kanały</Kicker>
      <h2 className="wr-h">{channelLabel(top)}: tu mieszkasz.</h2>
      <div className="wr-air" />
      {rows(5)}
      <div className="wr-grow" />
      {landlord}
    </>,
  )
}

function words(d: WrappedPersonal): SlideSpec | null {
  const w = d.words
  if (w === null || w.signature.length === 0) return null
  // "all" in a year's story = the year was too quiet and the whole history stands in for it.
  // In the chronicle the scope is "all" by definition and needs no excuse.
  const borrowed = w.scope === 'all' && d.period.year !== null
  return spec(
    'words',
    'words',
    'magenta',
    10,
    <>
      <Kicker>Twoje słowa{borrowed ? ' · cała historia' : ''}</Kicker>
      <h2 className="wr-h is-sm">Mówisz jak ty i nikt inny.</h2>
      <div className="wr-air" />
      <div className="wr-words">
        {w.signature.slice(0, 3).map((word) => (
          <div key={word.word} className={`wr-word${word.word.length > 12 ? ' is-long' : ''}`}>
            <b>{word.word}</b>
            <span>
              {word.onlyYou ? 'na serwerze tylko u ciebie' : `${dec(Math.min(word.multiplier, 99))}× częściej niż reszta`} ·{' '}
              {inMessages(word.count)}
            </span>
          </div>
        ))}
      </div>
      <p className="wr-p">Opatentuj to, zanim zrobi to ktoś inny.</p>
      <div className="wr-grow" />
      {borrowed && <p className="wr-note">W tym roku tekstu było mało, więc sięgam do całej historii.</p>}
      <Facts
        items={[
          w.vocabulary > 0 && { value: nf(w.vocabulary), label: `${plural(w.vocabulary, N.word)} w słowniku` },
          w.opener !== null && { value: `„${clip(w.opener, 12)}”`, label: `tak zaczynasz ${pct(w.openerShare)} wiadomości` },
          w.echo !== null && { value: `„${clip(w.echo, 14)}”`, label: `wysłane słowo w słowo ${count(w.echoCount, N.time)}` },
        ]}
        max={3}
        three
      />
    </>,
  )
}

function mostYou(d: WrappedPersonal): SlideSpec | null {
  if (d.mostYou === null) return null
  return spec(
    'most-you',
    'words',
    'tang',
    10,
    <>
      <Kicker>Najbardziej ty</Kicker>
      <h2 className="wr-h">Gdyby ktoś chciał cię podrobić, zacząłby od tego.</h2>
      <div className="wr-air" />
      <QuoteCard quote={d.mostYou} guildId={d.guild.id} channels={d.channels} variant="big" withYear={d.period.year === null} />
      <div className="wr-grow" />
      <p className="wr-p">Statystycznie najbardziej twoja wiadomość {d.period.year === null ? 'w historii' : 'roku'}. Słowo w słowo twój charakter pisma.</p>
    </>,
  )
}

function laugh(d: WrappedPersonal): SlideSpec | null {
  const l = d.laugh
  if (l === null) return null
  const copy = FACTION[l.faction]
  return spec(
    'laugh',
    'words',
    'magenta',
    9,
    <>
      <Kicker>Jak się śmiejesz</Kicker>
      <div className="wr-air" />
      <p className="wr-unit">Twoja frakcja w Sejmie śmiechu:</p>
      <Big text={factionName(l.faction)} />
      {copy && <p className="wr-p">{copy.line}</p>}
      <Rows
        items={l.factions.slice(0, 4).map((faction, i) => ({
          key: faction.label,
          label: factionName(faction.label),
          value: faction.value,
          accent: i === 0,
        }))}
      />
      <div className="wr-grow" />
      {l.longestLaugh !== null && (
        <p className="wr-p" style={{ overflowWrap: 'anywhere' }}>
          Rekord: <b>{clip(l.longestLaugh, 28)}</b> ({count(l.longestLaugh.length, N.sign)}
          {l.longestLaughLocal !== null && `, ${localDay(l.longestLaughLocal, d.period.year === null)}`}). Coś musiało być naprawdę dobre.
        </p>
      )}
      <Facts
        items={[
          { value: nf(l.laughMessages), label: `${plural(l.laughMessages, N.message)} ze śmiechem` },
          { value: pct(l.laughRate), label: 'tego, co piszesz, to śmiech' },
        ]}
      />
    </>,
  )
}

function diacritics(d: WrappedPersonal): SlideSpec | null {
  const x = d.diacritics
  if (x === null) return null
  const copy = DIACRITICS[x.label]
  return spec(
    'diacritics',
    'words',
    'tang',
    9,
    <>
      <Kicker>Ogonkometr{x.scope === 'all' && d.period.year !== null ? ' · cała historia' : ''}</Kicker>
      <h2 className="wr-h">{copy.title}</h2>
      <div className="wr-air" />
      <Big text={pct(x.share)} />
      <p className="wr-unit">słów ma u ciebie ogonki tam, gdzie powinny</p>
      <Gauge share={x.share} marker={x.serverShare} left="sie, zeby, juz" right="się, żeby, już" />
      <p className="wr-note">Kreska: średnia serwera ({pct(x.serverShare)}).</p>
      <p className="wr-p">{copy.line}</p>
      <div className="wr-grow" />
      <div className="wr-pair">
        <div>
          <b>{x.heroBare}</b>
          <span>× {nf(x.heroBareCount)}</span>
        </div>
        <em>kontra</em>
        <div>
          <b>{x.heroProper}</b>
          <span>× {nf(x.heroProperCount)}</span>
        </div>
      </div>
    </>,
  )
}

function swears(d: WrappedPersonal): SlideSpec | null {
  const s = d.swears
  if (s === null) return null
  if (s.cleanRecord) {
    return spec(
      'swears',
      'words',
      'magenta',
      8,
      <>
        <Kicker>Licznik przekleństw</Kicker>
        <div className="wr-grow" />
        <Big text="0" />
        <p className="wr-unit">przekleństw. Serio, zero.</p>
        <p className="wr-p">Czysta kartoteka. Babcia byłaby dumna, a reszta serwera trochę się ciebie boi.</p>
        <div className="wr-grow" />
        <div className="wr-chips">
          <Chip tone="solid">Kultura Osobista</Chip>
        </div>
      </>,
    )
  }
  const comma = s.commaShare !== null && s.commaShare >= 0.25
  return spec(
    'swears',
    'words',
    'magenta',
    9,
    <>
      <Kicker>Licznik przekleństw</Kicker>
      <div className="wr-air" />
      <Big value={s.total} />
      <p className="wr-unit">{plural(s.total, N.message)} z mięsem</p>
      {s.rank >= 1 && s.rank <= 3 && (
        <div className="wr-chips">
          <Chip tone="solid">{s.rank}. miejsce na serwerze</Chip>
        </div>
      )}
      <p className="wr-p">
        {comma
          ? `„Kurwa” w ${pct(s.commaShare ?? 0)} przypadków robi u ciebie za przecinek. Interpunkcja też musi z czegoś żyć.`
          : 'Kurde, szanuję. Emocje trzeba gdzieś zostawić.'}
      </p>
      <Rows
        items={s.roots.slice(0, 4).map((root, i) => ({ key: root.label, label: root.label, value: root.value, accent: i === 0 }))}
      />
      <div className="wr-grow" />
      <Facts
        items={[
          { value: dec(s.per100), label: 'na każde 100 wiadomości' },
          s.distinctForms > 1 && { value: nf(s.distinctForms), label: `${plural(s.distinctForms, N.form)} w repertuarze` },
          s.favouriteForm !== null && { value: `„${clip(s.favouriteForm, 12)}”`, label: 'ulubiona forma' },
        ]}
        max={3}
        three
      />
    </>,
  )
}

function style(d: WrappedPersonal): SlideSpec | null {
  const s = d.style
  if (s === null) return null
  const copy = ARCHETYPE[s.archetype]
  return spec(
    'style',
    'words',
    'tang',
    9,
    <>
      <Kicker>Twój styl pisania</Kicker>
      <div className="wr-air" />
      <h2 className="wr-h is-xl">{copy.title}</h2>
      <p className="wr-unit">{copy.line}</p>
      {s.trait !== null && (
        <p className="wr-p">
          {TRAIT[s.trait]} <span style={{ opacity: 0.8 }}>({pct(s.traitShare)} wiadomości)</span>
        </p>
      )}
      <div className="wr-grow" />
      <Facts
        items={[
          { value: nf(s.medianLength), label: `${plural(s.medianLength, N.sign)}: typowa wiadomość` },
          s.meanRun >= 1.3 && { value: dec(s.meanRun), label: 'wiadomości pod rząd, średnio' },
          s.longestMessageLength >= 200 && {
            value: nf(s.longestMessageLength),
            label: `${plural(s.longestMessageLength, N.sign)}: najdłuższa ściana${s.longestMessageLocal !== null ? `, ${localDay(s.longestMessageLocal, d.period.year === null)}` : ''}`,
          },
          s.monologueMessages >= 6 && {
            value: nf(s.monologueMessages),
            label: `wiadomości pod rząd: monolog${s.monologueLocal !== null ? `, ${localDay(s.monologueLocal, d.period.year === null)}` : ''}`,
          },
          s.stretchWord !== null &&
            s.stretchLength >= 5 && {
              value: `„${clip(s.stretchWord, 12)}”`,
              label: `rekord rozciągania: ${count(s.stretchLength, N.sign)} z rzędu`,
            },
        ]}
        max={4}
      />
    </>,
  )
}

function emoteQuiz(d: WrappedPersonal): SlideSpec | null {
  const q = d.emoteQuiz
  if (q === null || q.options.length < 2 || q.answer < 0 || q.answer >= q.options.length) return null
  const right = q.options[q.answer]
  const top = d.reactions?.topGiven ?? []
  return spec(
    'emote-quiz',
    'people',
    'quiz',
    0,
    <>
      <Kicker>Quiz · reakcje</Kicker>
      <Quiz
        id="emote-quiz"
        question="Zgadnij: którą emotką rzucasz najczęściej?"
        options={q.options.map((emote) => ({
          key: emote.id ?? emote.name,
          label: emote.id !== null ? emote.name : '',
          visual: <Emote emote={emote} size="2.6em" />,
        }))}
        answer={q.answer}
        right={`Trafione. ${count(q.answerCount, N.time)} ${inPeriod(d.period)}. Odruch bezwarunkowy.`}
        wrong={
          <>
            Pudło. To <Emote emote={right} size="1.3em" />, {count(q.answerCount, N.time)}. Palec wie lepiej niż głowa.
          </>
        }
      >
        {top.length > 1 && (
          <div className="wr-emote-row">
            {top.slice(0, 5).map((entry) => (
              <div key={entry.emote.id ?? entry.emote.name}>
                <Emote emote={entry.emote} size="2em" />
                {nf(entry.count)}
              </div>
            ))}
          </div>
        )}
      </Quiz>
    </>,
  )
}

function reactions(d: WrappedPersonal): SlideSpec | null {
  const r = d.reactions
  if (r === null || r.given + r.received === 0) return null
  const balance =
    r.given > r.received * 1.5
      ? 'Rozdajesz więcej, niż zbierasz. Mecenas kultury.'
      : r.received > r.given * 1.5
        ? 'Zbierasz więcej, niż rozdajesz. Gwiazda nie musi klaskać.'
        : 'Bilans prawie na zero. Uczciwa wymiana.'
  const funny = flattering(r.laughRank, 12) || r.laughRate >= 0.08
  return spec(
    'reactions',
    'people',
    'mint',
    10,
    <>
      <Kicker>Reakcje</Kicker>
      <div className="wr-air" />
      <div className="wr-versus">
        <div>
          <b>{nf(r.given)}</b>
          <span>{plural(r.given, ['rozdana', 'rozdane', 'rozdanych'])}</span>
        </div>
        <div>
          <b>{nf(r.received)}</b>
          <span>{plural(r.received, ['zebrana', 'zebrane', 'zebranych'])}</span>
        </div>
      </div>
      <Split parts={[r.given, r.received]} />
      <p className="wr-p">{balance}</p>
      {r.topReceived.length > 0 && (
        <div>
          <p className="wr-note" style={{ marginBottom: '0.5em' }}>
            Tym serwer odpowiada na to, co piszesz:
          </p>
          <div className="wr-emote-row">
            {r.topReceived.slice(0, 5).map((entry) => (
              <div key={entry.emote.id ?? entry.emote.name}>
                <Emote emote={entry.emote} size="2em" />
                {nf(entry.count)}
              </div>
            ))}
          </div>
        </div>
      )}
      <div className="wr-grow" />
      <Facts
        items={[
          r.fan !== null && { value: r.fan.member.name, label: `największy fan: ${count(r.fan.value, N.reaction)}. Należy się piwo.` },
          r.idol !== null && { value: r.idol.member.name, label: `tu klikasz najchętniej: ${count(r.idol.value, N.reaction)}` },
          funny && {
            value: pct(r.laughRate),
            label: flattering(r.laughRank, 12) ? `wiadomości kogoś śmieszy. ${r.laughRank}. miejsce.` : 'twoich wiadomości kogoś śmieszy',
          },
          r.medianReactionSeconds !== null && { value: seconds(r.medianReactionSeconds), label: 'refleks: tyle mija, zanim klikniesz' },
          r.firstReactions >= 5 && { value: nf(r.firstReactions), label: `${plural(r.firstReactions, N.time)} pierwsza reakcja jest twoja` },
          r.selfReactions >= 3 && { value: nf(r.selfReactions), label: `${plural(r.selfReactions, N.reaction)} pod własnymi wiadomościami. Pewność siebie.` },
          r.distinctEmotes >= 5 && { value: nf(r.distinctEmotes), label: `${plural(r.distinctEmotes, N.emote)} w arsenale` },
        ]}
        max={4}
      />
    </>,
  )
}

function hit(d: WrappedPersonal): SlideSpec | null {
  if (d.hit === null) return null
  // Most hits are memes, and a meme often comes without a single word.
  const picture = d.hit.memeAttachmentId !== null && d.hit.content.trim() === ''
  return spec(
    'hit',
    'people',
    'lilac',
    10,
    <>
      <Kicker>Hit {era(d)}</Kicker>
      <h2 className="wr-h">{picture ? 'Tym memem wygrywasz internet.' : 'Tą wiadomością wygrywasz internet.'}</h2>
      <div className="wr-air" />
      <QuoteCard quote={d.hit} guildId={d.guild.id} channels={d.channels} withYear={d.period.year === null} />
      <div className="wr-grow" />
      <p className="wr-p">
        {count(d.hit.reactors, N.person)} z reakcją. Szczyt kariery. Teraz już tylko obrona tytułu.
      </p>
    </>,
  )
}

function orbitQuiz(d: WrappedPersonal): SlideSpec | null {
  const p = d.people
  if (p === null || p.orbit.length < 4) return null
  const closest = p.orbit[0]
  const options = shuffled(p.orbit.slice(0, 4), `${d.member.id}:${d.period.key}:orbit`)
  return spec(
    'orbit-quiz',
    'people',
    'quiz',
    0,
    <>
      <Kicker>Quiz · ludzie</Kicker>
      <Quiz
        id="orbit-quiz"
        question="Zgadnij: kto jest najbliżej ciebie na serwerze?"
        options={options.map((bond) => ({ key: bond.member.id, label: bond.member.name, visual: <Av member={bond.member} size="2.8em" /> }))}
        answer={options.findIndex((bond) => bond.member.id === closest.member.id)}
        right={`Trafione. ${closest.member.name}. Wiecie o sobie stanowczo za dużo.`}
        wrong={`Pudło. To ${closest.member.name}. Liczby nie kłamią, ja też nie.`}
      >
        <Facts
          items={[
            closest.replies + closest.mentions > 0 && {
              value: nf(closest.replies + closest.mentions),
              label: 'odpowiedzi i pingów',
            },
            closest.chats > 0 && { value: nf(closest.chats), label: plural(closest.chats, ['wspólna rozmowa', 'wspólne rozmowy', 'wspólnych rozmów']) },
            closest.reactionsGiven + closest.reactionsReceived > 0 && {
              value: nf(closest.reactionsGiven + closest.reactionsReceived),
              label: 'reakcji w obie strony',
            },
            closest.voiceHours >= 1 && { value: hours(closest.voiceHours), label: 'razem na głosowym' },
          ]}
          max={4}
        />
      </Quiz>
    </>,
  )
}

function orbit(d: WrappedPersonal): SlideSpec | null {
  const p = d.people
  if (p === null || p.orbit.length === 0) return null
  const closest = p.orbit[0]
  return spec(
    'orbit',
    'people',
    'mint',
    10,
    <>
      <Kicker>Twoja orbita</Kicker>
      <h2 className="wr-h">
        Najbliżej: {closest.member.name}.{p.mutual ? ' Z wzajemnością.' : ''}
      </h2>
      <div className="wr-fill">
        <Orbit me={d.member} bonds={p.orbit.slice(0, 5)} />
      </div>
      <p className="wr-p">
        {p.mutual
          ? 'U tej osoby też jesteś numerem jeden. Rzadki przypadek symetrii w przyrodzie.'
          : `Co was łączy: ${BOND[closest.bond]}. Im bliżej środka, tym więcej was łączy.`}
      </p>
      <Facts
        items={[
          p.reachOf > 0 && { value: `${p.reach} z ${p.reachOf}`, label: 'osób w twoim zasięgu' },
          p.secretFan !== null && { value: p.secretFan.name, label: 'po cichu ma cię na szczycie swojej listy' },
        ]}
      />
    </>,
  )
}

function conversations(d: WrappedPersonal): SlideSpec | null {
  const c = d.conversations
  if (c === null || c.started + c.joined === 0) return null
  const rally = c.rally
  const other = rally === null ? null : rally.first.id === d.member.id ? rally.second : rally.first
  return spec(
    'conversations',
    'people',
    'lilac',
    10,
    <>
      <Kicker>Rozmowy</Kicker>
      <div className="wr-air" />
      <div className="wr-versus">
        <div>
          <b>{nf(c.started)}</b>
          <span>{plural(c.started, N.conversation)} zaczynasz</span>
        </div>
        <div>
          <b>{nf(c.joined)}</b>
          <span>do tylu dołączasz</span>
        </div>
      </div>
      <p className="wr-p">
        {c.started >= c.joined
          ? 'Częściej zaczynasz, niż dołączasz. Zapalnik serwera.'
          : 'Częściej dołączasz, niż zaczynasz. Czekasz na dobry moment i wchodzisz.'}
      </p>
      {c.summoned !== null && (
        <p className="wr-p">
          Kiedy zaczynasz, częściej niż zwykle przybiega <Person member={c.summoned} size="1.5em" /> ({pct(c.summonedRate)} rozmów).
        </p>
      )}
      {rally !== null && other !== null && (
        <div className="wr-record">
          <b>{nf(rally.turns)}</b>
          <span>
            Ping-pong {era(d)} z: {other.name}
          </span>
          <small>
            {plural(rally.turns, N.turn)} w {duration(rally.minutes)} · {channelByName(rally.channelName, d.channels)} · {localDay(rally.local, d.period.year === null)}
          </small>
        </div>
      )}
      <div className="wr-grow" />
      <Facts
        items={[
          c.lastWords > 0 && { value: nf(c.lastWords), label: `${plural(c.lastWords, N.time)} ostatnie słowo jest twoje` },
          c.medianReplySeconds !== null && { value: seconds(c.medianReplySeconds), label: 'twój refleks w odpowiadaniu' },
          c.fastestResponder !== null && {
            value: c.fastestResponder.member.name,
            label: `odpisuje ci najszybciej: ${seconds(c.fastestResponder.value)}`,
          },
        ]}
        max={4}
      />
    </>,
  )
}

function voice(d: WrappedPersonal): SlideSpec | null {
  const v = d.voice
  if (v === null || v.hours <= 0) return null
  const longest = v.longest
  return spec(
    'voice',
    'after',
    'tang',
    10,
    <>
      <Since text={sinceNote(d.period, d.period.voiceTrackedFromUtc)} />
      <Kicker>Głosowy</Kicker>
      <div className="wr-air" />
      <Big text={hoursValue(v.hours)} unit="h" />
      <p className="wr-unit">na kanałach głosowych</p>
      {flattering(v.rank, v.rankOf) && (
        <div className="wr-chips">
          <RankChip rank={v.rank} of={v.rankOf} />
        </div>
      )}
      <p className="wr-p">O czym było? Nikt nie pamięta. Ja też nie, nie nagrywam.</p>
      {longest !== null && (
        <div className="wr-record">
          <b>{dec(longest.hours)}</b>
          <span>{plural(longest.hours, N.hour)}: najdłuższa posiadówka. Krzesło prosi o litość.</span>
          <small>
            {utcDay(longest.startUtc, d.period.year === null)}
            {longest.with.length > 0 && ` · z: ${longest.with.slice(0, 3).map((m) => m.name).join(', ')}`}
          </small>
        </div>
      )}
      <div className="wr-grow" />
      <Facts
        items={[
          v.partner !== null && {
            value: v.partner.member.name,
            label: `${hours(v.partner.value)} razem${v.partnerMutual ? ', z wzajemnością' : ''}`,
          },
          v.days > 0 && { value: nf(v.days), label: `${plural(v.days, N.day)} z głosowym` },
          v.favouriteChannel !== null && { value: clip(v.favouriteChannel, 22), label: `ulubiony kanał: ${hours(v.favouriteChannelHours)}` },
          v.sittings > 0 && { value: nf(v.sittings), label: plural(v.sittings, N.sitting) },
        ]}
        max={4}
      />
    </>,
  )
}

function voiceHabits(d: WrappedPersonal): SlideSpec | null {
  const v = d.voice
  if (v === null) return null
  const facts: MaybeFact[] = [
    v.mutedShare >= 0.2 && { value: pct(v.mutedShare), label: 'czasu na mucie. Słuchasz. Podobno.' },
    v.nightHours >= 1 && { value: hours(v.nightHours), label: 'po północy' },
    v.opened >= 3 && { value: nf(v.opened), label: `${plural(v.opened, N.time)} otwierasz pusty kanał` },
    v.closed >= 3 && { value: nf(v.closed), label: `${plural(v.closed, N.time)} gasisz światło` },
    v.waitedMinutes >= 20 && { value: duration(v.waitedMinutes), label: 'czekania, aż ktoś dołączy. Wierność.' },
    v.streamingHours >= 1 && { value: hours(v.streamingHours), label: 'streamu ekranu' },
    v.biggestGathering >= 3 && { value: nf(v.biggestGathering), label: `${plural(v.biggestGathering, N.person)} naraz: twój rekord` },
    v.videoHours >= 1 && { value: hours(v.videoHours), label: 'z włączoną kamerką' },
    v.deafenedShare >= 0.1 && { value: pct(v.deafenedShare), label: 'czasu z wyłączonym dźwiękiem' },
    v.afkChannelHours >= 1 && { value: hours(v.afkChannelHours), label: 'na kanale AFK. Dobrze się spało?' },
    v.longestWaitMinutes >= 30 && { value: duration(v.longestWaitMinutes), label: 'najdłuższe czekanie w pustym kanale' },
  ]
  const shown = facts.filter(Boolean)
  const together = v.sharedHours + v.aloneHours
  if (shown.length < 3 || together <= 0) return null
  return spec(
    'voice-habits',
    'after',
    'sun',
    10,
    <>
      <Since text={sinceNote(d.period, d.period.voiceTrackedFromUtc)} />
      <Kicker>Głosowy · drobny druk</Kicker>
      <h2 className="wr-h">{pct(v.sharedHours / together)} czasu w towarzystwie.</h2>
      <div className="wr-air" />
      <Split parts={[v.sharedHours, v.aloneHours]} labels={[`z ludźmi: ${hours(v.sharedHours)}`, `solo: ${hours(v.aloneHours)}`]} />
      <p className="wr-p">
        {v.aloneHours > v.sharedHours
          ? 'Częściej trzymasz kanał, niż ktoś trzyma go z tobą. Latarnik.'
          : 'Gdzie ludzie, tam i ty. Kanał głosowy to twoja kuchnia na imprezie.'}
      </p>
      <div className="wr-grow" />
      <Facts items={facts} max={6} />
    </>,
  )
}

function games(d: WrappedPersonal): SlideSpec | null {
  const g = d.games
  if (g === null || g.top.length === 0) return null
  const top = g.top[0]
  const loyalty = LOYALTY[g.loyalty]
  const afk = g.afkGame
  return spec(
    'games',
    'after',
    'sun',
    10,
    <>
      <Since text={sinceNote(d.period, d.period.presenceTrackedFromUtc)} />
      <Kicker>Gry</Kicker>
      <h2 className="wr-h">
        {clip(top.name, 26)}: {hours(top.hours)}.
      </h2>
      <p className="wr-p">
        {g.topShare >= 0.7 && top.activeHours >= 100 ? 'To już nie hobby, to drugi etat.' : top.hours >= 100 ? 'Setka pękła. Gra powinna ci wysłać kartkę na święta.' : 'Numer jeden na twojej liście.'}
      </p>
      <div className="wr-air" />
      <Rows
        items={g.top.slice(0, 4).map((game, i) => ({
          key: game.name,
          label: game.name,
          value: game.hours,
          text: hours(game.hours),
          accent: i === 0,
        }))}
      />
      <div className="wr-chips">
        <Chip tone="solid">{loyalty.title}</Chip>
        {g.games > 1 && <Chip>{count(g.games, N.game)}</Chip>}
      </div>
      <p className="wr-p">{loyalty.line}</p>
      <div className="wr-grow" />
      <Facts
        items={[
          g.totalHours > 0 && { value: hours(g.activeHours), label: `przy klawiaturze, z ${hours(g.totalHours)} włączonych` },
          afk !== null && {
            value: clip(afk.name, 22),
            label: `gra się sama: ${hours(Math.max(0, afk.hours - afk.activeHours))} bez ciebie`,
          },
          g.longestSessionGame !== null && {
            value: hours(g.longestSessionHours),
            label: `najdłuższa sesja: ${clip(g.longestSessionGame, 26)}`,
          },
          g.lateNightGame !== null &&
            g.lateNightLocal !== null && {
              value: localTime(g.lateNightLocal),
              label: `najpóźniej: ${clip(g.lateNightGame, 26)}, ${localDay(g.lateNightLocal, d.period.year === null)}`,
            },
          g.coPlayer !== null && {
            value: g.coPlayer.member.name,
            label: `${hours(g.coPlayer.value)} razem${g.coPlayGame !== null ? `, najczęściej w ${clip(g.coPlayGame, 26)}` : ''}`,
          },
          g.lateNights >= 2 && { value: nf(g.lateNights), label: `${plural(g.lateNights, ['zarwana noc', 'zarwane noce', 'zarwanych nocy'])} przed dniem roboczym` },
          g.playedOnce.length > 0 && {
            value: nf(g.playedOnce.length),
            label: `odpalone raz: ${clip(g.playedOnce.slice(0, 2).join(', '), 28)}`,
          },
        ]}
        max={4}
      />
    </>,
  )
}

function musicAndScreens(d: WrappedPersonal): SlideSpec | null {
  const l = d.listening
  const dev = d.devices
  if (l === null && dev === null) return null
  const device = dev !== null ? DEVICE[dev.label] : null
  const listenFacts: MaybeFact[] =
    l === null
      ? []
      : [
          { value: nf(l.days), label: `${plural(l.days, N.day)} z muzyką` },
          l.longestHours >= 1 && { value: hours(l.longestHours), label: 'najdłuższy seans bez przerwy' },
          flattering(l.rank, l.rankOf) && { value: `${l.rank}. miejsce`, label: 'wśród słuchaczy serwera' },
        ]
  return spec(
    'music-screens',
    'after',
    'tang',
    10,
    <>
      <Since text={sinceNote(d.period, d.period.presenceTrackedFromUtc)} />
      <Kicker>{l !== null ? 'Muzyka w tle' : 'Ekrany'}</Kicker>
      <div className="wr-air" />
      {l !== null && <Big text={hoursValue(l.hours)} unit="h" />}
      {l !== null && <p className="wr-unit">ze Spotify w statusie</p>}
      {l !== null && (
        <p className="wr-p">
          {l.estimatedTracks !== null && l.estimatedTracks >= 10 ? `To jakieś ${nf(l.estimatedTracks)} utworów. ` : ''}
          Czego słuchasz, nie wiem. I może lepiej.
        </p>
      )}
      <Facts items={listenFacts} max={3} three={listenFacts.filter(Boolean).length === 3} />
      <div className="wr-grow" />
      {dev !== null && device !== null && (
        <>
          <p className="wr-kicker">Z czego siedzisz na Discordzie</p>
          <h2 className="wr-h is-sm">{device.title}</h2>
          <Split
            parts={[dev.desktopShare, dev.mobileShare, dev.webShare]}
            labels={[`komputer ${pct(dev.desktopShare)}`, `telefon ${pct(dev.mobileShare)}`, dev.webShare >= 0.01 ? `przeglądarka ${pct(dev.webShare)}` : '']}
          />
          <p className="wr-p">
            {device.line} Discord odpalony przez {hours(dev.onlineHours)}. Odpalony, co nie znaczy, że ktoś przy nim siedzi.
          </p>
        </>
      )}
    </>,
  )
}

function memes(d: WrappedPersonal): SlideSpec | null {
  const m = d.memes
  if (m === null || m.posted === 0) return null
  const tags = [...m.templates.slice(0, 2), ...m.tags.slice(0, 3)].map((entry) => entry.label)
  return spec(
    'memes',
    'after',
    'sun',
    10,
    <>
      <Kicker>Memy</Kicker>
      <Big value={m.posted} />
      <p className="wr-unit">{plural(m.posted, ['mem wrzucony', 'memy wrzucone', 'memów wrzuconych'])} na serwer</p>
      {flattering(m.rank, m.rankOf) && (
        <div className="wr-chips">
          <RankChip rank={m.rank} of={m.rankOf} />
        </div>
      )}
      {m.top !== null && m.top.memeAttachmentId !== null ? (
        <MemeImage attachmentId={m.top.memeAttachmentId} />
      ) : (
        <div className="wr-grow" />
      )}
      {m.top !== null && (
        <p className="wr-p">
          Twój najlepszy: {count(m.top.reactors, N.person)} z reakcją, {utcDay(m.top.createdAtUtc, d.period.year === null)}. Kurator sztuki współczesnej.
        </p>
      )}
      {(tags.length > 0 || m.franchise !== null) && (
        <div className="wr-chips">
          {m.franchise !== null && <Chip tone="solid">uniwersum: {clip(m.franchise, 18)}</Chip>}
          {tags.slice(0, 4).map((tag) => (
            <Chip key={tag}>{clip(tag, 24)}</Chip>
          ))}
        </div>
      )}
      <Facts
        items={[
          m.reactionsReceived > 0 && { value: nf(m.reactionsReceived), label: `${plural(m.reactionsReceived, N.reaction)} za memy` },
          m.reposts > 0 && { value: nf(m.reposts), label: `${plural(m.reposts, N.repost)}. Klasyka nie umiera.` },
        ]}
      />
    </>,
  )
}

function quirks(d: WrappedPersonal): SlideSpec | null {
  const q = d.quirks
  const typing = q.typing
  const facts: MaybeFact[] = [
    typing !== null && typing.ghosts >= 3 && { value: nf(typing.ghosts), label: `${plural(typing.ghosts, N.time)} zaczynasz pisać i… nic. Te trzy kropki widział każdy.` },
    q.edits >= 3 && { value: nf(q.edits), label: `${plural(q.edits, N.edit)} wiadomości. Perfekcjonizm to też choroba, ale ładna.` },
    q.botQuestions > 0 && { value: nf(q.botQuestions), label: `${plural(q.botQuestions, N.question)} do mnie. Koszt: ${usd(q.botCostUsd)}. Płaci admin.` },
    q.mentionsReceived >= 3 && { value: nf(q.mentionsReceived), label: `${plural(q.mentionsReceived, N.time)} ktoś cię pinguje. Ktoś tu na ciebie liczy.` },
    q.mostMentioned !== null && { value: q.mostMentioned.member.name, label: `twój ulubiony ping: ${count(q.mostMentioned.value, N.time)}` },
    q.deleted >= 2 && { value: nf(q.deleted), label: `${plural(q.deleted, ['usunięta wiadomość', 'usunięte wiadomości', 'usuniętych wiadomości'])}. Widziałem. Nic nie powiem.` },
    q.topDomain !== null && { value: clip(q.topDomain, 24), label: `ulubione źródło linków: ${count(q.topDomainCount, N.time)}` },
    q.capsMessages >= 3 && { value: nf(q.capsMessages), label: 'WIADOMOŚCI CAPSEM' },
    q.oldReactions >= 2 && {
      value: nf(q.oldReactions),
      label: `${plural(q.oldReactions, N.reaction)} pod starociami${q.oldestReactionYear !== null ? ` (najstarszy z ${q.oldestReactionYear})` : ''}. Archeologia.`,
    },
    q.pollVotes >= 2 && { value: nf(q.pollVotes), label: `${plural(q.pollVotes, N.vote)} w ankietach. Demokracja.` },
    q.nameChanges >= 1 && { value: nf(q.nameChanges), label: `${plural(q.nameChanges, ['zmiana nicku', 'zmiany nicku', 'zmian nicku'])}` },
    q.mostEditsOnOneMessage >= 3 && { value: nf(q.mostEditsOnOneMessage), label: `${plural(q.mostEditsOnOneMessage, ['poprawka', 'poprawki', 'poprawek'])} jednej wiadomości. Do skutku.` },
    q.emotesInText >= 5 && { value: nf(q.emotesInText), label: `${plural(q.emotesInText, ['emotka wklejona', 'emotki wklejone', 'emotek wklejonych'])} w tekst` },
    q.mentionsGiven >= 3 && { value: nf(q.mentionsGiven), label: `${plural(q.mentionsGiven, N.time)} kogoś pingujesz` },
  ]
  const shown = facts.filter(Boolean)
  const record = typing !== null && typing.recordSeconds !== null && typing.recordContent !== null
  if (shown.length < 3 && !record) return null
  return spec(
    'quirks',
    'after',
    'ink',
    11,
    <>
      <Kicker>Dziwactwa</Kicker>
      <h2 className="wr-h">Tego nikt nie liczy. Ja liczę.</h2>
      {record && typing !== null && typing.recordSeconds !== null && (
        <p className="wr-p">
          Rekord namysłu: {seconds(typing.recordSeconds)} pisania, żeby wysłać „{clip(typing.recordContent ?? '', 20)}”.
        </p>
      )}
      <div className="wr-grow" />
      <Facts items={facts} max={6} />
      {q.names.length > 1 && (
        <p className="wr-note" style={{ overflowWrap: 'anywhere' }}>
          Nicki: {clip(q.names.join(' → '), 90)}
        </p>
      )}
    </>,
  )
}

function card(d: WrappedPersonal): SlideSpec | null {
  const award = d.award
  if (award === null) return null
  const ticket = award.rarity === 'common'
  const stats: CardStat[] = []
  if (d.volume !== null) stats.push({ value: nf(d.volume.messages), label: plural(d.volume.messages, N.message) })
  if (d.voice !== null && d.voice.hours >= 1) stats.push({ value: hours(d.voice.hours), label: 'na głosowym' })
  if (d.reactions !== null && d.reactions.received > 0) stats.push({ value: nf(d.reactions.received), label: plural(d.reactions.received, ['zebrana reakcja', 'zebrane reakcje', 'zebranych reakcji']) })
  if (stats.length < 3 && d.streak !== null) stats.push({ value: nf(d.streak.activeDays), label: plural(d.streak.activeDays, ['aktywny dzień', 'aktywne dni', 'aktywnych dni']) })
  if (stats.length < 3 && d.history !== null) stats.push({ value: nf(d.history.allTimeMessages), label: 'wiadomości od początku' })

  const topEmote = d.reactions?.topGiven[0]?.emote ?? null
  const closest = d.people?.orbit[0]?.member ?? null
  const home = d.channels[0] ?? null
  const since = earlierYear(d.tenure.firstMessageUtc, d.tenure.joinedAtUtc)
  const serial = d.tenure.tenureRank > 0 ? `nr ${d.tenure.tenureRank}/${d.tenure.tenureOf}` : null

  return spec(
    'card',
    'finale',
    'gold',
    0,
    <>
      <Kicker>
        {ticket ? 'Twój bilet' : 'Twój tytuł'} · {periodName(d.period)}
      </Kicker>
      <h2 className="wr-h is-sm">{ticket ? 'Widownia to też część spektaklu.' : 'Ale jedno robisz tu najlepiej.'}</h2>
      <AwardCard
        award={award}
        edition={d.period.year === null ? 'kronika' : `edycja ${d.period.year}`}
        serial={serial}
        stats={stats}
        back={
          <>
            <div className="wr-card-top">
              <span>rewers</span>
              <span>{award.member.name}</span>
            </div>
            <div className="wr-card-back-title">{award.title}</div>
            {d.months !== null && <Columns values={d.months.counts} labels={[...MONTHS_SHORT].map((m) => m[0])} />}
            <div className="wr-list">
              {topEmote !== null && (
                <div>
                  <span>ulubiona emotka</span>
                  <b>
                    <Emote emote={topEmote} size="1.3em" />
                  </b>
                </div>
              )}
              {closest !== null && (
                <div>
                  <span>najbliżej</span>
                  <b>{clip(closest.name, 14)}</b>
                </div>
              )}
              {home !== null && (
                <div>
                  <span>dom</span>
                  <b>{channelLabel({ name: clip(home.name, 14), isVoice: home.isVoice })}</b>
                </div>
              )}
              {since !== null && (
                <div>
                  <span>na serwerze od</span>
                  <b>{since}</b>
                </div>
              )}
            </div>
          </>
        }
      />
      <p className="wr-hint">stuknij kartę, żeby ją odwrócić</p>
    </>,
  )
}

function outro(d: WrappedPersonal): SlideSpec {
  const lines: ReceiptLine[] = []
  const add = (label: string, value: string, show: boolean) => {
    if (show && lines.length < 10) lines.push({ label, value })
  }
  const v = d.volume
  const r = d.reactions
  add('Wiadomość', `x ${nf(v?.messages ?? 0)}`, v !== null)
  add('Słowo', `x ${nf(v?.words ?? 0)}`, v !== null && v.words > 0)
  add('Reakcja rozdana', `x ${nf(r?.given ?? 0)}`, r !== null && r.given >= 5)
  add('Reakcja zebrana', `x ${nf(r?.received ?? 0)}`, r !== null && r.received >= 5)
  add('Śmiech', `x ${nf(d.laugh?.laughMessages ?? 0)}`, d.laugh !== null)
  add('Mięso', `x ${nf(d.swears?.total ?? 0)}`, d.swears !== null && d.swears.total >= 5)
  add('Głosowy', hours(d.voice?.hours ?? 0), d.voice !== null && d.voice.hours >= 1)
  add('Gry', hours(d.games?.totalHours ?? 0), d.games !== null && d.games.totalHours >= 2)
  add('Spotify', hours(d.listening?.hours ?? 0), d.listening !== null && d.listening.hours >= 2)
  add('Mem', `x ${nf(d.memes?.posted ?? 0)}`, d.memes !== null && d.memes.posted >= 1)
  add('Pytanie do Wojtusia', `x ${nf(d.quirks.botQuestions)}`, d.quirks.botQuestions >= 1)
  add('Trzy kropki bez wiadomości', `x ${nf(d.quirks.typing?.ghosts ?? 0)}`, (d.quirks.typing?.ghosts ?? 0) >= 5)
  add('Edycja', `x ${nf(d.quirks.edits)}`, d.quirks.edits >= 3)

  const all = d.period.year === null
  const years = d.history?.years.filter((y) => y.messages > 0).length ?? 1
  const nextYear = all ? null : (d.period.year ?? 0) + 1
  const span =
    d.period.year === null
      ? `${utcYear(d.period.fromUtc) ?? ''}–${utcYear(d.period.toUtc) ?? ''}`
      : `1 stycznia – ${utcDay(new Date(new Date(d.period.toUtc).getTime() - 60_000).toISOString())}`

  return spec(
    'outro',
    'finale',
    'gold',
    0,
    <>
      <Kicker>Na wynos</Kicker>
      {lines.length >= 3 ? (
        <Receipt
          title="PARAGON NIEFISKALNY"
          subtitle={`${d.guild.name} · ${span} · kasjer: Wojtuś`}
          lines={lines}
          total={all ? count(years, N.year).toUpperCase() : '1 ROK'}
          footer={['DZIĘKUJEMY. ZWROTÓW NIE PRZYJMUJEMY.', nextYear !== null ? `ZAPRASZAMY W ${nextYear}.` : 'ZAPRASZAMY PONOWNIE.']}
          code={`${d.member.id}:${d.period.key}`}
        />
      ) : (
        <div className="wr-grow" />
      )}
      <div className="wr-grow" />
      <h2 className="wr-h" style={{ textAlign: 'center' }}>
        {all ? 'To była twoja kronika.' : 'To był twój rok.'}
      </h2>
      <p className="wr-p" style={{ textAlign: 'center' }}>
        {nextYear !== null ? `Widzimy się w ${nextYear}. Ja zostaję na warcie.` : 'Ja zostaję na warcie.'}
      </p>
      <QuizScore />
      <OutroActions other="server" />
    </>,
  )
}

function cap(text: string): string {
  return text.charAt(0).toUpperCase() + text.slice(1)
}

export function buildPersonalDeck(d: WrappedPersonal, privacy: StoryPrivacy = null): SlideSpec[] {
  // A quiet year (or the chronicle) opens with nostalgia; a busy year keeps it for the finale.
  const quiet = d.period.year === null || d.volume === null || d.volume.messages < 150
  const voiceSlide = voice(d)
  return compact([
    cover(d, privacy),
    quiet && tenure(d, 'intro'),
    volume(d),
    history(d),
    months(d),
    rhythm(d),
    streak(d),
    channels(d),
    words(d),
    mostYou(d),
    laugh(d),
    diacritics(d),
    swears(d),
    style(d),
    emoteQuiz(d),
    reactions(d),
    hit(d),
    orbitQuiz(d),
    orbit(d),
    conversations(d),
    voiceSlide,
    voiceSlide !== null && voiceHabits(d),
    games(d),
    musicAndScreens(d),
    memes(d),
    quirks(d),
    !quiet && tenure(d, 'finale'),
    card(d),
    outro(d),
  ])
}
