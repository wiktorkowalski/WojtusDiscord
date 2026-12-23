// The server story: a documentary first half ("what happened to us", told in second person
// plural), an awards gala at the end. Same rule as the personal deck: a null section or an
// empty list has no slide.
import type { CSSProperties } from 'react'
import { Columns, Duo, FactionYears, Heat, Lanes, Parliament, Seismograph, Timeline } from './charts'
import { RECORD, SERVER_RHYTHM, factionName, verdictLine } from './copy'
import { asOf, channelByName, channelLabel, compact, era, growth, periodName, sinceNote, spec, tadeusz } from './deckShared'
import {
  MONTHS,
  MONTHS_SHORT,
  WEEKDAYS,
  WEEKDAYS_HABIT,
  clip,
  compactPl,
  count,
  dec,
  duration,
  fromPeople,
  hourLabel,
  hours,
  hoursValue,
  inMessages,
  localDay,
  localTime,
  minutesBetween,
  nf,
  ofWeeks,
  parseLocal,
  pct,
  seconds,
  shuffled,
  toLocalStamp,
  usd,
  utcDay,
  utcMonthYear,
  utcTime,
  utcYear,
} from './format'
import { GuildIcon, OutroActions } from './Outro'
import { Av, Avatars, Big, Chip, Emote, Facts, Kicker, MemeImage, NewBadge, Person, QuoteCard, Rows, Since, Typing } from './parts'
import { N, plural } from './plural'
import { Quiz } from './Quiz'
import type { SlideSpec } from './story'
import type { WrappedAward, WrappedPersonValue, WrappedRarity, WrappedServer } from './types'

const GALA_PAGE = 6
const RARITY_ORDER: Record<WrappedRarity, number> = { common: -1, rare: 0, epic: 1, legendary: 2 }

function cover(d: WrappedServer): SlideSpec {
  const all = d.period.year === null
  const stamp = asOf(d.period)
  const v = d.volume
  return spec(
    'cover',
    'intro',
    'ink',
    7,
    <>
      <div className="wr-cover-mark">
        <GuildIcon guild={d.guild} />
        Wojtuś Wrapped · serwer
      </div>
      <div className="wr-grow" />
      <div className={`wr-cover-year${all ? ' is-word' : ''}`}>{all ? 'Kronika' : d.period.year}</div>
      <h2 className="wr-h is-xl">{d.guild.name}.</h2>
      <p className="wr-unit">
        {all ? `Wszystko od ${utcYear(d.period.fromUtc) ?? 'początku'}. ` : ''}
        {count(v.messages, N.message)}, {count(v.authors, N.person)}, jeden bot, który wszystko widział.
      </p>
      {stamp !== null && (
        <div className="wr-chips">
          <Chip>{stamp}</Chip>
        </div>
      )}
      <div className="wr-grow" />
      <Typing text="stuknij, żeby iść dalej · przytrzymaj, żeby zatrzymać" />
    </>,
  )
}

function volume(d: WrappedServer): SlideSpec {
  const v = d.volume
  const up = growth(v.messages, v.previousMessages)
  return spec(
    'volume',
    'numbers',
    'cobalt',
    9,
    <>
      <Kicker>Serwer w liczbach · {periodName(d.period)}</Kicker>
      <div className="wr-air" />
      <Big value={v.messages} format={v.messages >= 100_000 ? compactPl : nf} />
      <p className="wr-unit">{plural(v.messages, N.message)}. Wszystkie mam zapisane.</p>
      {up !== null && (
        <div className="wr-chips">
          <Chip tone="solid">{up}</Chip>
        </div>
      )}
      <p className="wr-p">{tadeusz(v.words, true)}</p>
      <div className="wr-grow" />
      <Facts
        items={[
          { value: nf(v.authors), label: `${plural(v.authors, N.person)} przy klawiaturze` },
          { value: nf(v.activeDays), label: `${plural(v.activeDays, N.day)}, w których ktoś coś napisał` },
          v.reactions > 0 && { value: nf(v.reactions), label: plural(v.reactions, N.reaction) },
          v.voiceHours >= 1 && { value: hours(v.voiceHours), label: 'na głosowym, licząc każdego osobno' },
          { value: nf(v.channels), label: `${plural(v.channels, N.channel)} w użyciu` },
          v.previousAuthors !== null &&
            v.authors > v.previousAuthors && { value: `+${v.authors - v.previousAuthors}`, label: 'piszących więcej niż rok temu' },
        ]}
      />
    </>,
  )
}

function timeline(d: WrappedServer): SlideSpec | null {
  const h = d.history
  if (h === null || h.years.length < 2) return null
  const verdict = verdictLine(h.verdict, h.verdictYear, false)
  return spec(
    'timeline',
    'numbers',
    'night',
    11,
    <>
      <Kicker>Kronika serwera</Kicker>
      <h2 className="wr-h">{verdict?.title ?? 'Rok po roku.'}</h2>
      {verdict && <p className="wr-p">{verdict.line}</p>}
      <div className="wr-fill">
        <Timeline years={h.years.slice(-12)} current={d.period.year} />
      </div>
      <p className="wr-note">Po prawej: emotka i najgłośniejsza osoba każdego roku. Razem: {nf(h.allTimeMessages)} wiadomości.</p>
    </>,
  )
}

function months(d: WrappedServer): SlideSpec | null {
  const m = d.months
  if (m === null) return null
  const best = m.bestMonth !== null ? m.bestMonth - 1 : null
  return spec(
    'months',
    'numbers',
    'ice',
    9,
    <>
      <Kicker>Puls roku</Kicker>
      <h2 className="wr-h">{best !== null ? `${cap(MONTHS[best])}: nie do zatrzymania.` : 'Rok miesiąc po miesiącu.'}</h2>
      <Columns
        values={m.counts}
        labels={[...MONTHS_SHORT]}
        peak={best}
        peakLabel={best !== null ? nf(m.counts[best]) : undefined}
        tall
      />
      {best !== null && (
        <p className="wr-p">
          {pct(m.bestMonthShare)} całego roku w jeden miesiąc. Nie wiem, co was wtedy napadło, ale wyglądało na ważne.
        </p>
      )}
      <div className="wr-grow" />
      <Facts
        items={[
          m.busiestDayLocal !== null && {
            value: nf(m.busiestDayCount),
            label: `najgłośniejszy dzień: ${localDay(m.busiestDayLocal)}`,
          },
          best !== null && { value: nf(m.counts[best]), label: `${plural(m.counts[best], N.message)}: ${MONTHS[best]}` },
        ]}
      />
    </>,
  )
}

function rhythm(d: WrappedServer): SlideSpec | null {
  const r = d.rhythm
  if (r === null) return null
  const copy = SERVER_RHYTHM[r.label]
  return spec(
    'rhythm',
    'numbers',
    'cobalt',
    9,
    <>
      <Kicker>Kiedy żyje serwer</Kicker>
      <h2 className="wr-h">{copy.title}.</h2>
      <div className="wr-air" />
      <Heat cells={r.heatmap} />
      <p className="wr-p">{copy.line}</p>
      <div className="wr-grow" />
      <Facts
        items={[
          { value: hourLabel(r.peakHour), label: 'godzina szczytu' },
          { value: WEEKDAYS[r.peakWeekday] ?? '', label: 'najgłośniejszy dzień tygodnia' },
          r.nightShare >= 0.02 && { value: pct(r.nightShare), label: 'wiadomości między północą a piątą' },
          r.latestNightLocal !== null && {
            value: localTime(r.latestNightLocal),
            label: `najpóźniejsza nocna: ${localDay(r.latestNightLocal, d.period.year === null)}`,
          },
        ]}
        max={4}
      />
    </>,
  )
}

function session(d: WrappedServer): SlideSpec | null {
  const s = d.session
  if (s === null || s.series.length === 0) return null
  const length = minutesBetween(s.startUtc, s.endUtc)
  return spec(
    'session',
    'numbers',
    'tang',
    11,
    <>
      <Kicker>Sesja {era(d)}</Kicker>
      <h2 className="wr-h">{duration(length)} gadania bez dłuższej przerwy.</h2>
      <div className="wr-air" />
      <Seismograph series={s.series} startUtc={s.startUtc} endUtc={s.endUtc} />
      <p className="wr-unit">
        {utcDay(s.startUtc, d.period.year === null)}: {count(s.messages, N.message)}, {count(s.authors, N.person)},{' '}
        {channelByName(s.topChannel, d.channels)}
      </p>
      {s.words.length > 0 && (
        <div className="wr-chips">
          {s.words.slice(0, 5).map((word) => (
            <Chip key={word}>{clip(word, 14)}</Chip>
          ))}
        </div>
      )}
      <div className="wr-grow" />
      {s.hit !== null ? (
        <QuoteCard quote={s.hit} guildId={d.guild.id} channels={d.channels} variant="compact" />
      ) : (
        <Rows items={personRows(s.people.slice(0, 3))} />
      )}
      {s.hit !== null && <Avatars members={s.people.map((p) => p.member)} max={8} size="1.9em" />}
    </>,
  )
}

function personRows(people: WrappedPersonValue[], text?: (value: number) => string) {
  return people.map((entry, i) => ({
    key: entry.member.id,
    label: entry.member.name,
    lead: <Av member={entry.member} size="1.9em" />,
    value: entry.value,
    text: text ? text(entry.value) : nf(entry.value),
    accent: i === 0,
  }))
}

function channels(d: WrappedServer): SlideSpec | null {
  const list = d.channels
  if (list.length === 0) return null
  const top = list[0]
  const rows = (
    <Rows
      items={list.slice(0, 5).map((channel, i) => ({
        key: channel.id,
        label: channelLabel(channel),
        value: channel.messages,
        text: `${nf(channel.messages)} · ${pct(channel.share)}`,
        accent: i === 0,
      }))}
    />
  )
  if (list.length >= 4 && top.messages > list[1].messages) {
    const options = shuffled(list.slice(0, 4), `${d.guild.id}:${d.period.key}:channels`)
    return spec(
      'channels',
      'numbers',
      'quiz',
      0,
      <>
        <Kicker>Quiz · kanały</Kicker>
        <Quiz
          id="channels"
          question="Zgadnij: który kanał był najgłośniejszy?"
          options={options.map((channel) => ({ key: channel.id, label: channelLabel(channel) }))}
          answer={options.findIndex((channel) => channel.id === top.id)}
          right={`Trafione. ${channelLabel(top)}: ${pct(top.share)} wszystkiego.`}
          wrong={`Pudło. To ${channelLabel(top)}: ${pct(top.share)} wszystkiego, co tu padło.`}
        >
          {rows}
        </Quiz>
      </>,
    )
  }
  return spec(
    'channels',
    'numbers',
    'ice',
    8,
    <>
      <Kicker>Kanały</Kicker>
      <h2 className="wr-h">{channelLabel(top)}: tu bije serce serwera.</h2>
      <div className="wr-air" />
      {rows}
      <div className="wr-grow" />
    </>,
  )
}

function authors(d: WrappedServer): SlideSpec | null {
  if (d.topAuthors.length < 2) return null
  const podium = d.topAuthors.slice(0, 3).reduce((sum, entry) => sum + entry.value, 0)
  return spec(
    'authors',
    'numbers',
    'ice',
    9,
    <>
      <Kicker>Najwięcej do powiedzenia</Kicker>
      <h2 className="wr-h">Podium gadulstwa.</h2>
      <div className="wr-air" />
      <Rows items={personRows(d.topAuthors.slice(0, 7))} />
      <div className="wr-grow" />
      <p className="wr-p">
        Pierwsza trójka to {pct(d.volume.messages > 0 ? podium / d.volume.messages : 0)} wszystkich wiadomości. Reszta też się starała.
      </p>
    </>,
  )
}

function records(d: WrappedServer): SlideSpec | null {
  const m = d.milestones
  if (d.records.length === 0 && m === null) return null
  const reached = m !== null && m.reached.length > 0 ? m.reached[m.reached.length - 1] : null
  return spec(
    'records',
    'numbers',
    'sun',
    11,
    <>
      <Kicker>Rekordy wszech czasów</Kicker>
      <h2 className="wr-h is-sm">Tablica wyników. Do pobicia.</h2>
      <div className="wr-air" />
      <div>
        {d.records.slice(0, 6).map((record) => (
          <div key={record.kind} className="wr-record">
            <b>{nf(record.value)}</b>
            <span>
              {RECORD[record.kind].title}
              {record.member !== null && `: ${record.member.name}`}
              {record.isNew && <NewBadge />}
            </span>
            <small>
              {RECORD[record.kind].unit(record.value)}
              {record.local !== null && ` · ${record.kind === 'season' ? record.local : localDay(record.local, !record.isNew)}`}
              {!record.isNew && record.bestInPeriod !== null && record.bestInPeriod > 0 && ` · w tym roku: ${nf(record.bestInPeriod)}`}
            </small>
          </div>
        ))}
      </div>
      <div className="wr-grow" />
      <Facts
        items={[
          reached !== null && {
            value: `${nf(reached.number)}.`,
            label: `wiadomość serwera: ${reached.author.name}, ${utcDay(reached.atUtc, d.period.year === null)}`,
          },
          m !== null && !d.period.isComplete && {
            value: nf(m.next),
            label: m.nextEstimateUtc !== null ? `następny próg, prognoza: ${utcMonthYear(m.nextEstimateUtc)}` : 'następny próg do zdobycia',
          },
        ]}
      />
    </>,
  )
}

function cohorts(d: WrappedServer): SlideSpec | null {
  const c = d.cohorts
  if (c === null || c.cohorts.length < 2) return null
  const best = c.cohorts.reduce((a, b) => (b.share > a.share ? b : a))
  const peak = c.cohorts.findIndex((cohort) => cohort.year === best.year)
  return spec(
    'cohorts',
    'numbers',
    'cobalt',
    10,
    <>
      <Kicker>Roczniki</Kicker>
      <h2 className="wr-h">Rocznik {best.year} trzyma mikrofon.</h2>
      <Columns
        values={c.cohorts.map((cohort) => cohort.share)}
        labels={c.cohorts.map((cohort) => `’${String(cohort.year).slice(-2)}`)}
        peak={peak}
        peakLabel={pct(best.share)}
        tall
      />
      <p className="wr-p">
        Kto zaczynał w {best.year}, ten odpowiada za {pct(best.share)} tego, co tu padło. Słupek to udział rocznika w wiadomościach.
      </p>
      <div className="wr-grow" />
      {c.debuts.length > 0 && (
        <div>
          <p className="wr-note" style={{ marginBottom: '0.45em' }}>
            Debiuty roku ({c.debuts.length}):
          </p>
          <Avatars members={c.debuts} max={8} size="2em" />
        </div>
      )}
      {c.oldGuard.length > 0 && (
        <div>
          <p className="wr-note" style={{ marginBottom: '0.45em' }}>
            {d.period.year === null ? 'Stara gwardia:' : 'Stara gwardia, dalej na posterunku:'}
          </p>
          <Avatars members={c.oldGuard} max={8} size="2em" />
        </div>
      )}
    </>,
  )
}

function words(d: WrappedServer): SlideSpec | null {
  const w = d.words
  if (w === null) return null
  const hasWord = w.wordOfYear !== null
  const hasMonths = w.monthWords.some((word) => word !== null)
  const greetings = w.greetings.slice(0, 5)
  if (!hasWord && !hasMonths && greetings.length === 0) return null
  const all = d.period.year === null
  const facts = (
    <Facts
      items={[
        w.words > 0 && { value: compactPl(w.words), label: `${plural(w.words, N.word)} razem` },
        w.swearsPer100 > 0 && { value: dec(w.swearsPer100), label: 'wiadomości z mięsem na każde 100' },
      ]}
    />
  )

  // No word stood out enough to be the word of the year: the greetings carry the slide.
  if (!hasWord && !hasMonths) {
    return spec(
      'words',
      'words',
      'magenta',
      9,
      <>
        <Kicker>Słownik serwera</Kicker>
        <h2 className="wr-h">Na dzień dobry mówicie „{clip(greetings[0].label, 22)}”.</h2>
        <div className="wr-air" />
        <Rows
          items={greetings.map((greeting, i) => ({
            key: greeting.label,
            label: `„${greeting.label}”`,
            value: greeting.value,
            accent: i === 0,
          }))}
        />
        <p className="wr-p">
          {w.swearsPer100 >= 3 ? 'Kultura musi być. Nawet jeśli zdanie później leci mięso.' : 'Kultura musi być. Wchodzi się z powitaniem.'}
        </p>
        <div className="wr-grow" />
        {facts}
      </>,
    )
  }

  return spec(
    'words',
    'words',
    'magenta',
    10,
    <>
      <Kicker>{hasWord ? `Słowo ${all ? 'serwera' : 'roku'}` : 'Słowa miesięcy'}</Kicker>
      <div className="wr-air" />
      {w.wordOfYear !== null && <Big text={w.wordOfYear} />}
      {w.wordOfYear !== null && (
        <p className="wr-unit">
          {inMessages(w.wordOfYearMessages)}, {fromPeople(w.wordOfYearAuthors)}.{!all && ' Żaden inny rok tak tego nie wałkował.'}
        </p>
      )}
      {w.wordOfYear !== null && w.wordOfYearRunnersUp.length > 0 && (
        <p className="wr-note">Na podium też: {w.wordOfYearRunnersUp.map((word) => `„${clip(word, 18)}”`).join(' i ')}.</p>
      )}
      {hasMonths && (
        <div>
          <p className="wr-note" style={{ marginBottom: '0.5em' }}>
            Słowo każdego miesiąca:
          </p>
          <div className="wr-monthwords">
            {w.monthWords.slice(0, 12).map((word, i) => (
              <div key={i} className={word === null ? 'is-empty' : undefined}>
                <small>{MONTHS_SHORT[i]}</small>
                <b>{word ?? '·'}</b>
              </div>
            ))}
          </div>
        </div>
      )}
      <div className="wr-grow" />
      {greetings.length > 0 && (
        <p className="wr-p">
          Witacie się tak:{' '}
          {greetings
            .slice(0, 3)
            .map((greeting) => `„${greeting.label}” (${nf(greeting.value)})`)
            .join(', ')}
          .
        </p>
      )}
      {facts}
    </>,
  )
}

function laughs(d: WrappedServer): SlideSpec | null {
  const l = d.laughs
  if (l === null || l.factions.length === 0) return null
  const winner = l.factions.reduce((a, b) => (b.seats > a.seats ? b : a))
  const majority = winner.seats >= 231
  // Who won which year. The same winner every single year reads better as one sentence.
  const first = l.byYear[0] ?? null
  const dynasty = l.byYear.length >= 2 && first !== null && l.byYear.every((entry) => entry.label === first.label)
  return spec(
    'laughs',
    'words',
    'night',
    11,
    <>
      <Kicker>Sejm śmiechu · 460 mandatów</Kicker>
      <h2 className="wr-h">
        Frakcja {factionName(winner.faction)} {majority ? 'rządzi samodzielnie.' : 'wygrywa, ale musi szukać koalicji.'}
      </h2>
      <div className="wr-air" />
      <Parliament factions={l.factions} />
      <div className="wr-grow" />
      {!dynasty && l.byYear.length >= 2 && <p className="wr-note">Kto wygrywał wybory w kolejnych latach:</p>}
      {!dynasty && <FactionYears byYear={l.byYear} />}
      <p className="wr-p">
        {dynasty && first !== null
          ? `${factionName(first.label)} rządzi nieprzerwanie od ${first.value}. Wybory są, wynik zawsze ten sam. `
          : ''}
        {count(l.laughMessages, N.message)} ze śmiechem. {dynasty ? 'Frekwencja dopisuje.' : 'Demokracja działa, frekwencja dopisuje.'}
      </p>
    </>,
  )
}

function emoteQuiz(d: WrappedServer): SlideSpec | null {
  const r = d.reactions
  if (r === null || r.topEmotes.length === 0) return null
  const top = r.topEmotes[0]
  const podium = (
    <div className="wr-emote-row">
      {r.topEmotes.slice(0, 6).map((entry) => (
        <div key={entry.emote.id ?? entry.emote.name}>
          <Emote emote={entry.emote} size="2.1em" />
          {nf(entry.count)}
        </div>
      ))}
    </div>
  )
  if (r.topEmotes.length >= 4 && top.count > r.topEmotes[1].count) {
    const options = shuffled(r.topEmotes.slice(0, 4), `${d.guild.id}:${d.period.key}:emotes`)
    return spec(
      'emote-quiz',
      'people',
      'quiz',
      0,
      <>
        <Kicker>Quiz · reakcje</Kicker>
        <Quiz
          id="emote-quiz"
          question="Zgadnij: która emotka rządzi serwerem?"
          options={options.map((entry) => ({
            key: entry.emote.id ?? entry.emote.name,
            label: entry.emote.id !== null ? entry.emote.name : '',
            visual: <Emote emote={entry.emote} size="2.6em" />,
          }))}
          answer={options.findIndex((entry) => entry === top)}
          right={`Trafione. ${count(top.count, N.time)}. Znacie się.`}
          wrong={
            <>
              Pudło. To <Emote emote={top.emote} size="1.3em" />: {count(top.count, N.time)}.
            </>
          }
        >
          {podium}
        </Quiz>
      </>,
    )
  }
  return spec(
    'emote-quiz',
    'people',
    'mint',
    8,
    <>
      <Kicker>Emotki serwera</Kicker>
      <h2 className="wr-h">Tym do siebie mówicie.</h2>
      <div className="wr-air" />
      {podium}
      <div className="wr-grow" />
    </>,
  )
}

function reactions(d: WrappedServer): SlideSpec | null {
  const r = d.reactions
  if (r === null || r.total === 0) return null
  return spec(
    'reactions',
    'people',
    'mint',
    10,
    <>
      <Kicker>Reakcje</Kicker>
      <div className="wr-air" />
      <Big value={r.total} format={r.total >= 100_000 ? compactPl : nf} />
      <p className="wr-unit">
        {plural(r.total, N.reaction)}, {count(r.distinctEmotes, N.emote)} w obiegu
      </p>
      <p className="wr-p">Po co pisać, skoro można kliknąć.</p>
      <div className="wr-two">
        {r.topGivers.length > 0 && (
          <div className="wr-mini">
            <p className="wr-note">Rozdają najwięcej</p>
            {r.topGivers.slice(0, 3).map((entry) => (
              <div key={entry.member.id}>
                <Av member={entry.member} />
                <b>{entry.member.name}</b>
                <em>{nf(entry.value)}</em>
              </div>
            ))}
          </div>
        )}
        {r.topReceivers.length > 0 && (
          <div className="wr-mini">
            <p className="wr-note">Zbierają najwięcej</p>
            {r.topReceivers.slice(0, 3).map((entry) => (
              <div key={entry.member.id}>
                <Av member={entry.member} />
                <b>{entry.member.name}</b>
                <em>{nf(entry.value)}</em>
              </div>
            ))}
          </div>
        )}
      </div>
      <div className="wr-grow" />
      <Facts
        items={[
          r.funniest !== null && { value: r.funniest.member.name, label: 'najczęściej rozśmiesza serwer' },
          r.fastestFinger !== null && {
            value: r.fastestFinger.member.name,
            label: `najszybszy palec: reakcja po ${seconds(r.fastestFinger.value)}`,
          },
        ]}
      />
    </>,
  )
}

function hit(d: WrappedServer): SlideSpec | null {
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
      <h2 className="wr-h">{picture ? 'Ten mem zebrał cały serwer.' : 'Ta wiadomość zebrała cały serwer.'}</h2>
      <div className="wr-air" />
      <QuoteCard quote={d.hit} guildId={d.guild.id} channels={d.channels} withYear={d.period.year === null} />
      <div className="wr-grow" />
      <p className="wr-p">{count(d.hit.reactors, N.person)} z reakcją. Więcej osób naraz zgadza się tu tylko co do pizzy.</p>
    </>,
  )
}

function duos(d: WrappedServer): SlideSpec | null {
  if (d.duos.length === 0) return null
  return spec(
    'duos',
    'people',
    'mint',
    10,
    <>
      <Kicker>Duety {era(d)}</Kicker>
      <h2 className="wr-h">Papużki nierozłączki.</h2>
      <p className="wr-p">Pary, które wybierają siebie nawzajem: w odpowiedziach, reakcjach i na głosowym.</p>
      <div className="wr-fill">
        <div className="wr-duos" style={{ '--n': Math.min(4, d.duos.length) } as CSSProperties}>
          {d.duos.slice(0, 4).map((pair, i) => (
            <Duo
              key={`${pair.first.id}:${pair.second.id}`}
              pair={pair}
              index={i}
              note={[
                pair.chats > 0 ? `${nf(pair.chats)} ${plural(pair.chats, N.conversation)}` : null,
                pair.reactions > 0 ? `${nf(pair.reactions)} ${plural(pair.reactions, N.reaction)}` : null,
                pair.replies > 0 ? `${nf(pair.replies)} ${plural(pair.replies, N.reply)}` : null,
                pair.voiceHours >= 1 ? `${hours(pair.voiceHours)} na głosowym` : null,
              ]
                .filter(Boolean)
                .join(' · ')}
            />
          ))}
        </div>
      </div>
    </>,
  )
}

function rally(d: WrappedServer): SlideSpec | null {
  const r = d.rally
  const m = d.monologue
  if (r === null && m === null) return null
  return spec(
    'rally',
    'people',
    'lilac',
    10,
    <>
      <Kicker>
        {r !== null ? 'Ping-pong' : 'Monolog'} {era(d)}
      </Kicker>
      <div className="wr-air" />
      {r !== null && <Big value={r.turns} />}
      {r !== null && (
        <p className="wr-unit">
          {plural(r.turns, N.turn)} na zmianę w {duration(r.minutes)}
        </p>
      )}
      {r !== null && (
        <div className="wr-duo">
          <Avatars members={[r.first, r.second]} size="2.6em" />
          <b>
            {r.first.name} + {r.second.name}
          </b>
          <span>
            {channelByName(r.channelName, d.channels)} · {localDay(r.local, d.period.year === null)}
          </span>
        </div>
      )}
      {r !== null && <p className="wr-p">Nikt trzeci nie śmiał się wtrącić. I dobrze.</p>}
      <div className="wr-grow" />
      {m !== null && (
        <div className="wr-record">
          <b>{nf(m.value)}</b>
          <span>
            Monolog {era(d)}: {m.member.name}
          </span>
          <small>wiadomości pod rząd. Nikt nie przerwał, nikt nie śmiał.</small>
        </div>
      )}
    </>,
  )
}

function voice(d: WrappedServer): SlideSpec | null {
  const v = d.voice
  if (v === null || v.personHours <= 0) return null
  const g = v.biggestGathering
  const ritual = v.ritual
  return spec(
    'voice',
    'after',
    'tang',
    11,
    <>
      <Since text={sinceNote(d.period, d.period.voiceTrackedFromUtc)} />
      <Kicker>Głosowy</Kicker>
      <div className="wr-air" />
      <Big text={hoursValue(v.personHours)} unit="h" />
      <p className="wr-unit">na kanałach głosowych, {count(v.people, N.person)}</p>
      <Rows items={personRows(v.topPeople.slice(0, 4), hours)} />
      <div className="wr-grow" />
      {g !== null && (
        <div>
          <p className="wr-note" style={{ marginBottom: '0.45em' }}>
            Największa posiadówka: {count(g.size, N.person)} naraz, {utcDay(g.atUtc, d.period.year === null)}, {g.channelName}
          </p>
          <Avatars members={g.people} max={9} size="1.9em" />
        </div>
      )}
      <Facts
        items={[
          v.longestSitting !== null && {
            value: hours(v.longestSitting.value),
            label: `bez wstawania: ${v.longestSitting.member.name}`,
          },
          v.topPair !== null && {
            value: hours(v.topPair.voiceHours),
            label: `razem: ${v.topPair.first.name} + ${v.topPair.second.name}`,
          },
          v.topChannels.length > 0 && { value: clip(v.topChannels[0].label, 22), label: `ulubiony kanał: ${hours(v.topChannels[0].value)}` },
          ritual !== null && {
            value: `${WEEKDAYS_HABIT[ritual.weekday] ?? ''}`,
            label: `o ${hourLabel(ritual.hour)}: wasz rytuał, ${ritual.hits} ${ofWeeks(ritual.weeks)}`,
          },
        ]}
        max={4}
      />
    </>,
  )
}

function night(d: WrappedServer): SlideSpec | null {
  const n = d.voice?.night ?? null
  if (n === null || n.lanes.length === 0) return null
  const ritual = d.voice?.ritual ?? null
  const all = d.period.year === null
  const endHour = parseLocal(toLocalStamp(n.endUtc))?.hour ?? 12
  const late = endHour < 7
  return spec(
    'night',
    'after',
    'night',
    11,
    <>
      <Since text={sinceNote(d.period, d.period.voiceTrackedFromUtc)} />
      <Kicker>Noc {era(d)} na głosowym</Kicker>
      <h2 className="wr-h">
        {utcDay(n.startUtc, all)}: {n.peak >= 2 ? `${count(n.peak, N.person)} naraz.` : `${hours(n.personHours)} na głosowym.`}
      </h2>
      <div className="wr-fill">
        <Lanes startUtc={n.startUtc} endUtc={n.endUtc} lanes={n.lanes} />
      </div>
      <p className="wr-p">
        Od {utcTime(n.startUtc)} do {utcTime(n.endUtc)}, razem {hours(n.personHours)} siedzenia.{' '}
        {late ? 'Rano nikt nie był z siebie dumny.' : 'Sąsiedzi pozdrawiają.'}
      </p>
      {ritual !== null && ritual.regulars.length > 0 && (
        <div>
          <p className="wr-note" style={{ marginBottom: '0.45em' }}>
            Stały skład rytuału ({WEEKDAYS_HABIT[ritual.weekday]}, {hourLabel(ritual.hour)}):
          </p>
          <Avatars members={ritual.regulars} max={8} size="1.9em" />
        </div>
      )}
    </>,
  )
}

function games(d: WrappedServer): SlideSpec | null {
  const g = d.games
  if (g === null || g.top.length === 0) return null
  const top = g.top[0]
  const squad = g.squad
  return spec(
    'games',
    'after',
    'sun',
    10,
    <>
      <Since text={sinceNote(d.period, d.period.presenceTrackedFromUtc)} />
      <Kicker>Gry</Kicker>
      <h2 className="wr-h">
        Gra {era(d)}: {clip(top.name, 24)}.
      </h2>
      <p className="wr-p">
        {count(top.players, N.player)}, {hours(top.activeHours)}. Nikt się nie umawiał, wszyscy tam byli.
      </p>
      <div className="wr-air" />
      <Rows
        items={g.top.slice(0, 5).map((game, i) => ({
          key: game.name,
          label: game.name,
          value: game.players,
          text: `${game.players} os. · ${hours(game.activeHours)}`,
          accent: i === 0,
        }))}
      />
      <div className="wr-grow" />
      {squad !== null && (
        <div>
          <p className="wr-note" style={{ marginBottom: '0.45em' }}>
            Pełny skład: {count(squad.size, N.person)} naraz w {clip(squad.game, 22)}, {utcDay(squad.atUtc, d.period.year === null)}
          </p>
          <Avatars members={squad.players} max={8} size="1.9em" />
        </div>
      )}
      <Facts
        items={[
          { value: hours(g.activeHours), label: `grania, ${count(g.games, N.game)}, ${count(g.players, N.player)}` },
          g.topPlayer !== null && { value: g.topPlayer.member.name, label: `${hours(g.topPlayer.value)} w grach. Zawodowiec.` },
          d.topListener !== null && {
            value: d.topListener.member.name,
            label: `radiowęzeł: ${hours(d.topListener.value)} ze Spotify w statusie`,
          },
        ]}
        max={4}
      />
    </>,
  )
}

function memes(d: WrappedServer): SlideSpec | null {
  const m = d.memes
  if (m === null || m.posted === 0) return null
  const tags = [...m.franchises.slice(0, 2), ...m.templates.slice(0, 2), ...m.tags.slice(0, 2)].map((entry) => entry.label)
  return spec(
    'memes',
    'after',
    'tang',
    10,
    <>
      <Kicker>Memy</Kicker>
      <Big value={m.posted} />
      <p className="wr-unit">{plural(m.posted, N.meme)} w obiegu</p>
      {m.top !== null && m.top.memeAttachmentId !== null ? <MemeImage attachmentId={m.top.memeAttachmentId} /> : <div className="wr-grow" />}
      {m.top !== null && (
        <p className="wr-p">
          Mem {era(d)}: <Person member={m.top.author} size="1.4em" />, {count(m.top.reactors, N.person)} z reakcją.
        </p>
      )}
      {tags.length > 0 && (
        <div className="wr-chips">
          {tags.slice(0, 5).map((tag) => (
            <Chip key={tag}>{clip(tag, 24)}</Chip>
          ))}
        </div>
      )}
      <Facts
        items={[
          m.topPosters.length > 0 && {
            value: m.topPosters[0].member.name,
            label: `fabryka memów: ${count(m.topPosters[0].value, N.meme)}`,
          },
          m.reposts > 0 && { value: nf(m.reposts), label: `${plural(m.reposts, N.repost)}. Klasyka nie umiera.` },
        ]}
      />
    </>,
  )
}

function bot(d: WrappedServer): SlideSpec | null {
  const b = d.bot
  if (b === null || (b.questions === 0 && b.blindHours < 1)) return null
  return spec(
    'bot',
    'after',
    'ink',
    10,
    <>
      <Kicker>Scena po napisach · spowiedź Wojtusia</Kicker>
      <div className="wr-air" />
      <h2 className="wr-h">Ja też mam swoje statystyki.</h2>
      <p className="wr-p">
        {b.questions > 0
          ? `Odpowiedziałem na ${count(b.questions, N.question)}. Niczego nie żałuję.`
          : 'Głównie patrzyłem i notowałem. Taka praca.'}
      </p>
      <div className="wr-grow" />
      <Facts
        items={[
          b.questions > 0 && { value: nf(b.questions), label: `${plural(b.questions, N.question)} do mnie` },
          b.costUsd > 0 && { value: usd(b.costUsd), label: 'tyle kosztowało myślenie. Płaci admin.' },
          b.topAsker !== null && { value: b.topAsker.member.name, label: `najbardziej dociekliwa osoba: ${count(b.topAsker.value, N.question)}` },
          b.blindHours >= 1 && { value: hours(b.blindHours), label: 'przespałem. Co się wtedy działo, zostaje między wami.' },
          b.outages > 0 && { value: nf(b.outages), label: plural(b.outages, N.outage) },
          b.longestOutageMinutes >= 5 && { value: duration(b.longestOutageMinutes), label: 'najdłuższa drzemka' },
        ]}
      />
    </>,
  )
}

function gala(d: WrappedServer): SlideSpec[] {
  if (d.awards.length === 0) return []
  // The loudest awards come last, like at any gala.
  const ordered = [...d.awards].sort((a, b) => RARITY_ORDER[a.rarity] - RARITY_ORDER[b.rarity])
  const pages: WrappedAward[][] = []
  for (let i = 0; i < ordered.length; i += GALA_PAGE) pages.push(ordered.slice(i, i + GALA_PAGE))
  return pages.map((page, index) =>
    spec(
      `gala-${index + 1}`,
      'finale',
      'gold',
      12,
      <>
        <Kicker>
          Gala · {index + 1}/{pages.length}
        </Kicker>
        <h2 className="wr-h is-sm">
          {index === 0 ? 'Każdy coś wygrywa. Jury było jednogłośne. Jury to ja.' : index === pages.length - 1 ? 'I nagrody główne.' : 'A nagroda wędruje do…'}
        </h2>
        <div className="wr-fill">
          <div className="wr-gala" style={{ '--n': page.length } as CSSProperties}>
            {page.map((award, i) => (
              <div key={`${award.key}:${award.member.id}`} className={`wr-gala-row is-${award.rarity}`} style={{ '--i': i } as CSSProperties}>
                <Av member={award.member} />
                <div>
                  <b>{award.title}</b>
                  <small>
                    <strong>{award.member.name}</strong> · {award.reason}
                  </small>
                </div>
                <em>{award.emote ? <Emote emote={award.emote} fallback={award.emoji} /> : award.emoji}</em>
              </div>
            ))}
          </div>
        </div>
      </>,
    ),
  )
}

function outro(d: WrappedServer): SlideSpec {
  const v = d.volume
  const nextYear = d.period.year === null ? null : d.period.year + 1
  // The directory is everybody who wrote, reacted or sat on voice; an award takes a bit more.
  const audience = d.members.filter((entry) => entry.awardTitle === null).length
  const cast = d.members.length - audience
  return spec(
    'outro',
    'finale',
    'gold',
    0,
    <>
      <Kicker>Napisy końcowe</Kicker>
      <div className="wr-grow" />
      <h2 className="wr-h is-xl">{d.period.year === null ? 'To była wasza kronika.' : 'To był wasz rok.'}</h2>
      <p className="wr-unit">{nextYear !== null ? `Widzimy się w ${nextYear}. Ja zostaję na warcie.` : 'Ja zostaję na warcie.'}</p>
      <p className="wr-p">
        Reżyseria, scenariusz, montaż i catering: Wojtuś.
        {cast > 0 && audience > 0 && ` W obsadzie: ${count(cast, N.person)} z nagrodą. Na widowni: ${count(audience, N.person)}. Bez widowni nie ma kina.`}
      </p>
      <div className="wr-grow" />
      <Facts
        items={[
          { value: v.messages >= 100_000 ? compactPl(v.messages) : nf(v.messages), label: plural(v.messages, N.message) },
          { value: nf(v.authors), label: plural(v.authors, N.person) },
          v.reactions > 0 && { value: nf(v.reactions), label: plural(v.reactions, N.reaction) },
          v.voiceHours >= 1 && { value: hours(v.voiceHours), label: 'na głosowym' },
        ]}
        max={4}
      />
      <OutroActions other="me" />
    </>,
  )
}

function cap(text: string): string {
  return text.charAt(0).toUpperCase() + text.slice(1)
}

export function buildServerDeck(d: WrappedServer): SlideSpec[] {
  return compact([
    cover(d),
    volume(d),
    timeline(d),
    months(d),
    rhythm(d),
    session(d),
    channels(d),
    authors(d),
    records(d),
    cohorts(d),
    words(d),
    laughs(d),
    emoteQuiz(d),
    reactions(d),
    hit(d),
    duos(d),
    rally(d),
    voice(d),
    night(d),
    games(d),
    memes(d),
    bot(d),
    ...gala(d),
    outro(d),
  ])
}
