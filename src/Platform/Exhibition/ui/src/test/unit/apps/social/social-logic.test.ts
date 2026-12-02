import { describe, expect, it } from 'vitest'
import {
  countdownParts,
  editMinutesLeft,
  gifGate,
  gifLabel,
  messageFate,
  parseTime,
  pollLabels,
  stickerOf,
} from '@/components/apps/social/social-logic'
import { socialChoicesSchema } from '@/components/apps/social/social-schemas'
import socialApp from '@/mock/fixtures/social.app.json'

// What ScorpioSlack's page works out from a tenant's settings before the application is asked: the time of the
// countdown, where the GIF quota stands, what the filter will do to a message, the names of a poll's options.

const second = 1000
const minute = 60 * second
const hour = 60 * minute
const day = 24 * hour

describe('the time of the platform', () => {
  it('reads a time with its zone, with or without a fraction', () => {
    expect(parseTime('2026-12-08T10:00:00Z')).toBe(Date.UTC(2026, 11, 8, 10, 0, 0))
    expect(parseTime('2026-12-08T10:00:00.5Z')).toBe(Date.UTC(2026, 11, 8, 10, 0, 0, 500))
    expect(parseTime('2026-12-08T10:00:00.123Z')).toBe(Date.UTC(2026, 11, 8, 10, 0, 0, 123))
  })

  it('takes the seven digits of fraction that the platform writes, cut to milliseconds', () => {
    expect(parseTime('2026-12-08T10:00:00.1234567Z')).toBe(Date.UTC(2026, 11, 8, 10, 0, 0, 123))
    expect(parseTime('2026-12-08T10:00:00.9999999Z')).toBe(Date.UTC(2026, 11, 8, 10, 0, 0, 999))
    expect(parseTime('2026-12-08T10:00:00.0000001Z')).toBe(Date.UTC(2026, 11, 8, 10, 0, 0))
  })

  it('applies an offset in place of Z', () => {
    expect(parseTime('2026-12-08T10:00:00+02:00')).toBe(Date.UTC(2026, 11, 8, 8, 0, 0))
    expect(parseTime('2026-12-08T10:00:00.1234567-05:30')).toBe(Date.UTC(2026, 11, 8, 15, 30, 0, 123))
  })

  it.each([
    [undefined],
    [null],
    [''],
    ['soon'],
    ['2026-12-08'],
    ['2026-12-08T10:00:00'],
    ['2026-12-08 10:00:00Z'],
    ['2026-12-08T10:00:00.12345678Z'],
    ['2026-02-30T10:00:00Z'],
    ['2026-12-08T25:00:00Z'],
    ['2026-13-08T10:00:00Z'],
  ])('answers nothing for %s, which is no time', (text) => {
    expect(parseTime(text)).toBeUndefined()
  })
})

describe('the countdown', () => {
  const end = Date.UTC(2026, 11, 8, 10, 0, 0)

  it('splits what is left into days, hours, minutes and seconds', () => {
    expect(countdownParts(end, end - 7 * day)).toEqual({ days: 7, hours: 0, minutes: 0, seconds: 0, over: false })
    expect(countdownParts(end, end - (6 * day + 23 * hour + 59 * minute + 58 * second))).toEqual({
      days: 6,
      hours: 23,
      minutes: 59,
      seconds: 58,
      over: false,
    })
  })

  it('counts whole seconds only, so a clock never shows a second that has not begun', () => {
    expect(countdownParts(end, end - 1999).seconds).toBe(1)
    expect(countdownParts(end, end - 999)).toEqual({ days: 0, hours: 0, minutes: 0, seconds: 0, over: false })
  })

  it('stands at zero once the end has come', () => {
    expect(countdownParts(end, end)).toEqual({ days: 0, hours: 0, minutes: 0, seconds: 0, over: true })
    expect(countdownParts(end, end + day)).toEqual({ days: 0, hours: 0, minutes: 0, seconds: 0, over: true })
  })
})

describe('where the GIFs of a channel stand', () => {
  const gifs = { enabled: true, rating: 'pg', favourites: ['thumbs-up'], quotaPerDay: 10 }

  it('is open while the quota is not used up, with what is left', () => {
    expect(gifGate(gifs, 0)).toEqual({ kind: 'open', posted: 0, quota: 10, left: 10 })
    expect(gifGate(gifs, 3)).toEqual({ kind: 'open', posted: 3, quota: 10, left: 7 })
    expect(gifGate(gifs, 9)).toEqual({ kind: 'open', posted: 9, quota: 10, left: 1 })
  })

  it('is reached with the last GIF of the quota, and stays so beyond it', () => {
    expect(gifGate(gifs, 10)).toEqual({ kind: 'reached', posted: 10, quota: 10 })
    expect(gifGate({ ...gifs, quotaPerDay: 2 }, 5)).toEqual({ kind: 'reached', posted: 5, quota: 2 })
  })

  it('is frozen with a quota of zero, whatever was posted before', () => {
    expect(gifGate({ ...gifs, quotaPerDay: 0 }, 0)).toEqual({ kind: 'frozen', posted: 0, quota: 0 })
    expect(gifGate({ ...gifs, quotaPerDay: 0 }, 3)).toEqual({ kind: 'frozen', posted: 3, quota: 0 })
  })

  it('is off when the workspace switched GIFs off, before any quota is looked at', () => {
    expect(gifGate({ ...gifs, enabled: false }, 0)).toEqual({ kind: 'off', posted: 0 })
    expect(gifGate({ ...gifs, enabled: false, quotaPerDay: 0 }, 0).kind).toBe('off')
  })

  it('has no limit without a quota, and counts all the same', () => {
    expect(gifGate({ enabled: true }, 4)).toEqual({ kind: 'unlimited', posted: 4 })
    expect(gifGate(undefined, 0)).toEqual({ kind: 'unlimited', posted: 0 })
  })
})

describe('what the channel will do with a canned message', () => {
  const { messages } = socialChoicesSchema.parse(socialApp.choices)
  const cookies = messages.find((message) => message.id === 'cookies')!
  const submarine = messages.find((message) => message.id === 'submarine')!
  const monologue = messages.find((message) => message.id === 'monologue')!

  it('masks the rude one while the filter is on, and only that one', () => {
    const settings = { moderation: { profanityFilter: true }, messages: { maxLength: 4000 } }

    expect(messageFate(submarine, settings)).toBe('masked')
    expect(messageFate(cookies, settings)).toBe('asWritten')
    expect(messageFate(monologue, settings)).toBe('asWritten')
  })

  it('lets the rude one through as written when the filter is off or not set', () => {
    expect(messageFate(submarine, { moderation: { profanityFilter: false } })).toBe('asWritten')
    expect(messageFate(submarine, {})).toBe('asWritten')
  })

  it('refuses a message that is longer than messages.maxLength, before the filter is looked at', () => {
    expect(monologue.text).toHaveLength(362)
    expect(messageFate(monologue, { messages: { maxLength: 361 } })).toBe('tooLong')
    expect(messageFate(monologue, { messages: { maxLength: 362 } })).toBe('asWritten')
    expect(messageFate(submarine, { messages: { maxLength: 10 }, moderation: { profanityFilter: true } })).toBe(
      'tooLong',
    )
  })
})

describe('the names of a poll', () => {
  it('reads the two options out of a question of the form "this or that?"', () => {
    expect(pollLabels('Big red button or friendly teal toggle?')).toEqual({
      a: 'Big red button',
      b: 'Friendly teal toggle',
    })
    expect(pollLabels('  hammock OR volcano ??')).toEqual({ a: 'Hammock', b: 'Volcano' })
  })

  it('names nothing when the question has no such form', () => {
    expect(pollLabels('Should the device have cupholders?')).toEqual({})
    expect(pollLabels('Red or teal or both?')).toEqual({})
    expect(pollLabels('or what?')).toEqual({})
    expect(pollLabels(undefined)).toEqual({})
  })
})

describe('the stickers', () => {
  it('has a drawing for the three favorites of Globex, and the plain one for any other', () => {
    expect(stickerOf('thumbs-up')).toBe('thumbs-up')
    expect(stickerOf('volcano-high-five')).toBe('volcano-high-five')
    expect(stickerOf('evil-laugh-but-friendly')).toBe('evil-laugh-but-friendly')
    expect(stickerOf('monorail-wave')).toBe('plain')
    expect(stickerOf('')).toBe('plain')
  })

  it('reads a name as words', () => {
    expect(gifLabel('volcano-high-five')).toBe('Volcano high five')
    expect(gifLabel('evil_laugh--but-friendly')).toBe('Evil laugh but friendly')
    expect(gifLabel('ok')).toBe('Ok')
    expect(gifLabel('---')).toBe('---')
  })
})

describe('the edit window of a message', () => {
  const posted = Date.UTC(2026, 11, 1, 10, 0, 0)

  it('counts the whole minutes that are left of messages.editWindowMinutes', () => {
    expect(editMinutesLeft(posted, 15, posted)).toBe(15)
    expect(editMinutesLeft(posted, 15, posted + 1)).toBe(15)
    expect(editMinutesLeft(posted, 15, posted + 14 * minute)).toBe(1)
    expect(editMinutesLeft(posted, 15, posted + 14 * minute + 1)).toBe(1)
  })

  it('is zero once the window closed', () => {
    expect(editMinutesLeft(posted, 15, posted + 15 * minute)).toBe(0)
    expect(editMinutesLeft(posted, 15, posted + hour)).toBe(0)
    expect(editMinutesLeft(posted, 0, posted)).toBe(0)
  })

  it('says nothing without a window or a time', () => {
    expect(editMinutesLeft(posted, undefined, posted)).toBeUndefined()
    expect(editMinutesLeft(undefined, 15, posted)).toBeUndefined()
    expect(editMinutesLeft(posted, 15, undefined)).toBeUndefined()
  })
})
