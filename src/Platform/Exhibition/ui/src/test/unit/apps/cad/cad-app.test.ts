import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { DOMWrapper, VueWrapper } from '@vue/test-utils'
import { http, HttpResponse } from 'msw'
import CadApp from '@/components/apps/cad/CadApp.vue'
import type { SimulationResult } from '@/components/apps/cad/cad-schemas'
import { startMockRun } from '@/mock/stage'
import { useAnnouncerStore } from '@/stores/announcer'
import { useAppFeedStore } from '@/stores/app-feeds'
import { tenantsOf, type LooseTenant } from '../../../answers'
import { mountInApp, settle } from '../../../helpers'
import { mockConfig, mockHooks, useMockBackends } from '../../../mock-backends'
import { preferReducedMotion, useFrames, type Frames } from './frames'

// The page of LooneyCAD on the mock backends: what a visitor sees of the tenant's configuration, what a drop comes
// to and how the scene plays it, and that the page follows the platform from poll to poll without a reload.

const server = useMockBackends()

const anvilLogistics = 'exe.acme.cad.anvil-logistics'
const drops = `${mockConfig.apps.cad}/api/tenants/:key/simulations`

type Host = VueWrapper

beforeEach(() => {
  // Most tests look at what a drop comes to, not at how it moves: with less motion the scene stands at once.
  preferReducedMotion(true)
})

afterEach(() => {
  vi.useRealTimers()
  vi.unstubAllGlobals()
  server.events.removeAllListeners()
})

async function openCad(path = '/apps/cad') {
  const mounted = await mountInApp(CadApp, { path })
  await vi.waitFor(() => expect(mounted.host.find('[data-test="tenant-band"]').exists()).toBe(true))
  await settle()
  return mounted
}

/** The page with motion: the scene plays by the frames that the test hands out. */
async function openMovingCad(): Promise<{ host: Host; frames: Frames }> {
  preferReducedMotion(false)
  const { host } = await openCad()
  return { host, frames: useFrames() }
}

const ledge = (host: Host) => host.find('[data-test="cad-ledge"]')
const scene = (host: Host) => host.find('[data-test="cad-stage"] [data-test="cad-scene"]')
const sign = (host: Host) => host.find('[data-test="cad-sign"]')
const picker = (host: Host) => host.find('[data-test="cad-picker"]')
const partCard = (host: Host, part: string) => picker(host).find(`[data-part="${part}"]`)
const dropButton = (host: Host) => host.find('[data-test="cad-drop"]')
const verdict = (host: Host) => host.find('[data-test="cad-verdict"]')
const dropRows = (host: Host) => host.findAll('[data-test="cad-drops"] li')
const notice = (host: Host) => ledge(host).find('[data-test="act-notice"]')
/** What the page said in the live region of the layout, which is in the page before any answer. */
const spoken = () => useAnnouncerStore().messages.map((message) => message.text)
/** A fact of the page by the path of its setting, inside a panel. */
const fact = (panel: DOMWrapper<Element>, path: string) => panel.find(`[data-setting="${path}"]`)
const factValue = (panel: DOMWrapper<Element>, path: string) =>
  fact(panel, path).find('[data-test="fact-value"]').text()
const paths = (panel: DOMWrapper<Element>) => panel.findAll('[data-test="path"]').map((path) => path.text())
/** The captions of the still pictures, each on one line. */
const captions = (stills: DOMWrapper<Element>) =>
  stills.findAll('figcaption').map((caption) => caption.text().replaceAll(/\s+/g, ' '))

async function pick(host: Host, part: string): Promise<void> {
  await partCard(host, part).find('input').setValue(true)
  await settle()
}

/** Drops the picked part and waits until the application answered. */
async function drop(host: Host): Promise<void> {
  await dropButton(host).trigger('click')
  await vi.waitFor(() => {
    expect(host.find('[data-test="verdict-empty"]').exists() && !notice(host).exists()).toBe(false)
    expect(verdict(host).text()).not.toContain('Asking LooneyCAD')
  })
  await settle()
}

/** Asks the application for its tenants now, as the next poll would. */
async function poll(): Promise<void> {
  await useAppFeedStore().feed('cad').refresh()
  await settle()
}

/** Another visitor starts a scenario, and the application reads the platform a moment later. */
async function play(scenario: string): Promise<void> {
  expect(startMockRun(scenario, 'other', Date.now()).ok).toBe(true)
  vi.setSystemTime(Date.now() + 6000)
  await poll()
}

/** The tenants of the application with something changed, in place of the mock's own answer. */
const tenantsWith = (change: (tenant: LooseTenant) => void) =>
  http.get(`${mockConfig.apps.cad}/api/tenants`, () =>
    HttpResponse.json(tenantsOf('cad', (tenants) => change(tenants[0]!))),
  )

const result = (change: Partial<SimulationResult> = {}): SimulationResult => ({
  part: 'anvil-1t',
  kind: 'anvil',
  weightKg: 1000,
  suspended: true,
  hangTimeMs: 3000,
  falls: false,
  drawing: { style: 'cel-shaded', outlines: true, speedLines: true },
  verdict: 'The worker held it over the ledge, then let go. Nothing pulled, so it drifted off.',
  ...change,
})

/** The application answers a drop with this result, whatever the mock would make of it. */
const dropAnswers = (answer: SimulationResult) =>
  http.post(drops, () =>
    HttpResponse.json({
      outcome: 'Done',
      result: answer,
      state: { startedAt: '2026-12-01T10:00:00Z', simulations: [answer] },
      now: new Date().toISOString(),
    }),
  )

describe('the ledge of LooneyCAD', () => {
  it('shows the scene with the first part waiting, and nothing dropped yet', async () => {
    const { host } = await openCad()

    expect(ledge(host).find('h3').text()).toBe('The ledge')
    expect(scene(host).attributes('role')).toBe('img')
    expect(scene(host).attributes('aria-label')).toBe(
      'A mesa with a ledge. The One-ton anvil waits on the ledge, and the worker stands by.',
    )
    expect(scene(host).attributes('data-phase')).toBe('idle')
    expect(scene(host).attributes('data-worker')).toBe('waiting')
    expect(scene(host).find('[data-test="scene-part"] [data-drawing="anvil"]').exists()).toBe(true)
    expect(sign(host).exists()).toBe(false)

    expect(host.find('[data-test="verdict-empty"]').text()).toBe('Nothing dropped yet. Pick a part and let it go.')
    expect(host.find('[data-test="drops-empty"]').text()).toBe('No drops yet in this session.')
    expect(notice(host).exists()).toBe(false)
  })

  it('offers the parts of the tenant catalog as radio buttons, each with a friendly name and a drawing', async () => {
    const { host } = await openCad()

    expect(picker(host).element.tagName).toBe('FIELDSET')
    expect(picker(host).find('legend').text()).toBe('Pick a part')
    const radios = picker(host).findAll('input[type="radio"]')
    expect(radios).toHaveLength(6)
    expect(new Set(radios.map((radio) => radio.attributes('name'))).size).toBe(1)
    expect(radios.map((radio) => (radio.element as HTMLInputElement).checked)).toEqual([
      true,
      false,
      false,
      false,
      false,
      false,
    ])

    const cards = picker(host).findAll('label')
    expect(cards.map((card) => card.attributes('data-part'))).toEqual([
      'anvil-1t',
      'anvil-10t',
      'grand-piano',
      'safe',
      'dehydrated-boulder',
      'anvil-100t',
    ])
    expect(cards.map((card) => card.find('[data-test="part-label"]').text())).toEqual([
      'One-ton anvil',
      'Ten-ton anvil',
      'Grand piano',
      'Safe',
      'Dehydrated boulder',
      'Hundred-ton anvil',
    ])
    expect(cards.map((card) => card.find('svg [data-drawing]').attributes('data-drawing'))).toEqual([
      'anvil',
      'anvil',
      'piano',
      'safe',
      'boulder',
      'anvil',
    ])
    // The kind and the weight are the application's own: a part tells them once it was dropped.
    expect(cards.some((card) => card.find('[data-test="part-known"]').exists())).toBe(false)
    expect(picker(host).text()).toContain('A part says what it is and what it weighs once it was dropped.')
    // The drawings are decoration; the names are the text.
    expect(cards.every((card) => card.find('svg').attributes('aria-hidden') === 'true')).toBe(true)
  })

  it('says beside each control which setting decides it', async () => {
    const { host } = await openCad()
    const dials = host.find('[data-test="cad-dials"]')

    expect(factValue(dials, 'simulation.gravity')).toBe('0 m/s²')
    expect(fact(dials, 'simulation.gravity').find('[data-test="fact-note"]').text()).toBe('Off: a part drifts away')
    expect(paths(fact(dials, 'simulation.gravity'))).toEqual(['simulation.gravity'])
    expect(factValue(dials, 'job.suspend.hangTimeMs')).toBe('3 s')
    expect(paths(fact(dials, 'job.suspend.hangTimeMs'))).toEqual(['job.suspend.hangTimeMs'])

    expect(host.find('[data-test="drawn-line"]').text()).toBe('cel-shaded, with outlines, with speed lines')
    expect(paths(host.find('[data-test="cad-drawn"]'))).toEqual([
      'rendering.style',
      'rendering.outlines',
      'rendering.speedLines',
    ])
    expect(paths(picker(host))).toEqual(['catalogParts'])

    const decides = host.find('[data-test="cad-decides"]')
    expect(decides.findAll('dt').map((term) => term.text())).toEqual([
      'Whether the worker holds it:',
      'For how long:',
      'Whether it then falls:',
      'How the scene is drawn:',
    ])
    expect(paths(decides)).toEqual([
      'job.scan.objects',
      'job.scan.minWeightKg',
      'job.suspend.hangTimeMs',
      'simulation.gravity',
      'rendering.style',
      'rendering.outlines',
      'rendering.speedLines',
    ])
  })

  it('puts the picked part on the ledge', async () => {
    const { host } = await openCad()

    await pick(host, 'grand-piano')

    expect(partCard(host, 'grand-piano').attributes('data-picked')).toBe('true')
    expect(partCard(host, 'anvil-1t').attributes('data-picked')).toBeUndefined()
    expect(scene(host).find('[data-test="scene-part"] [data-drawing="piano"]').exists()).toBe(true)
    expect(scene(host).attributes('aria-label')).toContain('The Grand piano waits on the ledge')
  })
})

describe('a drop, as the scene plays it', () => {
  it('holds the part beside the ledge with a sign and a countdown, lets go, and lets it drift off', async () => {
    const { host, frames } = await openMovingCad()

    await pick(host, 'anvil-10t')
    await drop(host)

    // The answer is there, and the page does not tell it before the scene did.
    expect(host.find('[data-test="verdict-playing"]').text()).toBe('The simulation is playing.')
    expect(host.find('[data-test="verdict-text"]').exists()).toBe(false)
    expect(dropRows(host)).toHaveLength(1)
    expect(dropRows(host)[0]!.find('[data-test="drop-outcome"]').text()).toBe('In the air')
    expect(dropRows(host)[0]!.find('button').exists()).toBe(false)
    expect(host.find('[data-test="cad-skip"]').exists()).toBe(true)

    // A second into the hang: the claw is on the part, and two of the three seconds are left.
    await frames.run(550 + 1000)
    expect(scene(host).attributes('data-phase')).toBe('hang')
    expect(scene(host).attributes('data-worker')).toBe('holding')
    expect(scene(host).find('[data-claw]').attributes('data-claw')).toBe('closed')
    const closedClaw = scene(host).find('[data-claw] path').attributes('d')
    // The cable reaches down to the top of the part.
    expect(Number(scene(host).find('.cable').attributes('y2'))).toBeGreaterThan(90)
    expect(scene(host).find('[data-test="scene-countdown"]').text()).toBe('2.0 s')
    expect(sign(host).text()).toContain('The worker holds it')
    expect(sign(host).find('[data-test="sign-countdown"]').text()).toBe('2.0 s')
    expect(scene(host).attributes('aria-label')).toBe('The Ten-ton anvil is off the ledge. The outcome follows below.')

    // The time is up: the worker lets go.
    await frames.run(2000 + 200)
    expect(scene(host).attributes('data-phase')).toBe('release')
    expect(scene(host).find('[data-claw]').attributes('data-claw')).toBe('open')
    // The open claw is another drawing than the closed one, and it is back up at the jib.
    expect(scene(host).find('[data-claw] path').attributes('d')).not.toBe(closedClaw)
    expect(Number(scene(host).find('.cable').attributes('y2'))).toBeLessThan(90)
    expect(sign(host).text()).toBe('The worker lets go')
    expect(scene(host).find('[data-test="scene-countdown"]').exists()).toBe(false)

    // Nothing pulls, so it drifts: no speed lines, no puff.
    await frames.run(200 + 1500)
    expect(scene(host).attributes('data-phase')).toBe('drift')
    expect(sign(host).text()).toBe('Nothing pulls. It drifts off.')
    expect(scene(host).find('[data-test="speed-lines"]').exists()).toBe(false)
    expect(scene(host).find('[data-test="puff"]').exists()).toBe(false)

    await frames.run(3000)
    expect(scene(host).attributes('data-phase')).toBe('gone')
    expect(sign(host).text()).toBe('Gone')
    expect(host.find('[data-test="verdict-text"]').text()).toBe(
      'The worker held it over the ledge, then let go. Nothing pulled, so it drifted off.',
    )
    expect(host.find('[data-test="verdict-summary"]').text()).toBe(
      'Ten-ton anvil: anvil, 10,000 kg. Held for 3 s. Drifted off.',
    )
    expect(verdict(host).find('[role="status"]').exists()).toBe(true)
    expect(dropRows(host)[0]!.find('[data-test="drop-outcome"]').text()).toBe('Held for 3 s · Drifted off')
    expect(host.find('[data-test="cad-skip"]').exists()).toBe(false)
    // The next one waits on the ledge already, and the picker knows what the part is.
    expect(scene(host).find('[data-test="scene-waiting"] [data-drawing="anvil"]').exists()).toBe(true)
    expect(partCard(host, 'anvil-10t').find('[data-test="part-known"]').text()).toBe('anvil, 10,000 kg')
    expect(scene(host).attributes('aria-label')).toBe('The Ten-ton anvil left the ledge. Drifted off.')
  })

  it('does not hold the dehydrated boulder: the worker takes no notice, and it drifts off at once', async () => {
    const { host, frames } = await openMovingCad()

    await pick(host, 'dehydrated-boulder')
    await drop(host)
    await frames.run(550 + 150)

    expect(scene(host).attributes('data-phase')).toBe('notice')
    expect(scene(host).attributes('data-worker')).toBe('ignoring')
    expect(sign(host).text()).toBe('The worker takes no notice')

    await frames.run(150 + 3600 + 50)
    expect(host.find('[data-test="verdict-text"]').text()).toBe(
      'The worker took no notice of it, and nothing pulled. It drifted off the ledge.',
    )
    expect(host.find('[data-test="verdict-summary"]').text()).toBe(
      'Dehydrated boulder: boulder, 2 kg. Not held. Drifted off.',
    )
  })

  it('brings the scene back into view when a part is dropped, smoothly', async () => {
    const { host, frames } = await openMovingCad()
    const scrolled = vi.fn()
    host.find('[data-test="cad-stage"]').element.parentElement!.scrollIntoView = scrolled

    await drop(host)
    await frames.run(100)

    // The nearest edge: a scene that is on the screen already does not move.
    expect(scrolled).toHaveBeenCalledExactlyOnceWith({ block: 'nearest', behavior: 'smooth' })
  })

  it('skips to the end on request', async () => {
    const { host, frames } = await openMovingCad()

    await drop(host)
    await frames.run(900)
    await host.find('[data-test="cad-skip"]').trigger('click')
    await settle()

    expect(scene(host).attributes('data-phase')).toBe('gone')
    expect(host.find('[data-test="verdict-text"]').exists()).toBe(true)
    expect(host.find('[data-test="cad-skip"]').exists()).toBe(false)
  })

  it('plays a drop of the list again without asking the application', async () => {
    const { host, frames } = await openMovingCad()
    let asked = 0
    server.events.on('request:start', ({ request }) => {
      asked += request.method === 'POST' ? 1 : 0
    })

    await drop(host)
    await frames.run(10_000)
    expect(asked).toBe(1)
    await pick(host, 'safe')

    const again = dropRows(host)[0]!.find('button')
    expect(again.text()).toBe('Play again')
    expect(again.attributes('aria-label')).toBe('Play again: One-ton anvil. Held for 3 s. Drifted off.')
    const scrolled = vi.fn()
    host.find('[data-test="cad-stage"]').element.parentElement!.scrollIntoView = scrolled
    await again.trigger('click')
    await settle()
    await frames.run(550 + 500)

    expect(asked).toBe(1)
    // The row is far under the scene on a phone: the scene comes back on the screen.
    expect(scrolled).toHaveBeenCalledExactlyOnceWith({ block: 'nearest', behavior: 'smooth' })
    expect(scene(host).attributes('data-phase')).toBe('hang')
    expect(host.find('[data-test="verdict-playing"]').exists()).toBe(true)
    // The part of the drop is picked again, and its row keeps its outcome: it is no news.
    expect(partCard(host, 'anvil-1t').attributes('data-picked')).toBe('true')
    expect(dropRows(host)).toHaveLength(1)
    expect(dropRows(host)[0]!.find('[data-test="drop-outcome"]').text()).toBe('Held for 3 s · Drifted off')
  })

  it('shows a drop on its way: the part at the edge, the button busy, the verdict asked for', async () => {
    const { host } = await openCad()
    let release!: () => void
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    // The application takes its time; the mock answers once the gate opens.
    let asked = 0
    server.use(
      http.post(drops, async () => {
        asked++
        await gate
      }),
    )

    await dropButton(host).trigger('click')
    await settle()

    expect(scene(host).attributes('data-phase')).toBe('edge')
    expect(scene(host).attributes('aria-label')).toBe('The One-ton anvil sits at the edge of the ledge.')
    expect(sign(host).text()).toBe('Asking LooneyCAD')
    expect(verdict(host).text()).toContain('Asking LooneyCAD what happens.')
    // Busy, not disabled: the button keeps the focus of a keyboard, and a second press asks nothing.
    expect(dropButton(host).attributes('aria-disabled')).toBe('true')
    expect(dropButton(host).attributes('aria-busy')).toBe('true')
    expect(dropButton(host).attributes('disabled')).toBeUndefined()
    await dropButton(host).trigger('click')
    expect(asked).toBe(1)
    expect(dropRows(host)).toHaveLength(0)

    release()
    await vi.waitFor(() => expect(host.find('[data-test="verdict-text"]').exists()).toBe(true))
    await settle()
    expect(dropButton(host).attributes('aria-disabled')).toBeUndefined()
    expect(dropButton(host).attributes('aria-busy')).toBeUndefined()
    expect(dropRows(host)).toHaveLength(1)
  })

  it('shortens a hang of a minute and a fall of minutes on screen, and prints the real numbers', async () => {
    const { host, frames } = await openMovingCad()
    server.use(dropAnswers(result({ hangTimeMs: 60_000, falls: true, fallMs: 200_000 })))

    await drop(host)
    expect(
      host
        .find('[data-test="cad-shortened"]')
        .findAll('li')
        .map((line) => line.text()),
    ).toEqual([
      'The hang is 60 s in the simulation. The scene shows it in 12 s.',
      'The fall is 200 s in the simulation. The scene shows it in 6 s.',
    ])

    // Half of the twelve seconds on screen is half of the minute on the countdown.
    await frames.run(550 + 6000)
    expect(sign(host).find('[data-test="sign-countdown"]').text()).toBe('30.0 s')

    await frames.run(6000 + 400 + 6000 + 900 + 50)
    expect(scene(host).attributes('data-phase')).toBe('landed')
    expect(host.find('[data-test="verdict-summary"]').text()).toContain('Held for 60 s. Fell in 200 s.')
  })
})

describe('a drop with less motion', () => {
  it('is three still pictures with the numbers, and the verdict at once', async () => {
    const { host } = await openCad()

    await pick(host, 'safe')
    await drop(host)

    const stills = host.find('[data-test="cad-stills"]')
    expect(stills.element.tagName).toBe('OL')
    expect(stills.attributes('aria-label')).toBe('The drop in three pictures')
    expect(captions(stills)).toEqual([
      '1. The worker holds it for 3 s.',
      '2. Then the worker lets go.',
      '3. Nothing pulls. It drifts off.',
    ])
    const pictures = stills.findAll('[data-test="cad-scene"]')
    expect(pictures.map((picture) => picture.attributes('data-phase'))).toEqual(['hang', 'release', 'drift'])
    expect(pictures.map((picture) => picture.attributes('aria-label'))).toEqual([
      'Picture 1 of 3',
      'Picture 2 of 3',
      'Picture 3 of 3',
    ])
    expect(pictures[0]!.find('[data-test="scene-countdown"]').text()).toBe('3.0 s')
    expect(pictures.every((picture) => picture.find('[data-drawing="safe"]').exists())).toBe(true)
    // The one moving scene is gone, and nothing is left to skip.
    expect(host.find('[data-test="cad-stage"]').exists()).toBe(false)
    expect(host.find('[data-test="cad-skip"]').exists()).toBe(false)

    expect(host.find('[data-test="verdict-text"]').text()).toBe(
      'The worker held it over the ledge, then let go. Nothing pulled, so it drifted off.',
    )
    expect(dropRows(host)[0]!.find('[data-test="drop-outcome"]').text()).toBe('Held for 3 s · Drifted off')
  })

  it('brings the pictures into view at once: a smooth scroll is motion too', async () => {
    const { host } = await openCad()
    const scrolled = vi.fn()
    host.find('[data-test="cad-stage"]').element.parentElement!.scrollIntoView = scrolled

    await drop(host)

    expect(scrolled).toHaveBeenCalledExactlyOnceWith({ block: 'nearest', behavior: 'auto' })
  })

  it('shows the edge, no notice and the fall for a part that nobody held and gravity took', async () => {
    const { host } = await openCad()
    server.use(dropAnswers(result({ suspended: false, hangTimeMs: 0, falls: true, fallMs: 2019 })))

    await drop(host)

    const stills = host.find('[data-test="cad-stills"]')
    expect(captions(stills)).toEqual([
      '1. The part goes off the ledge.',
      '2. The worker takes no notice.',
      '3. It falls for 2.02 s and lands.',
    ])
    expect(stills.findAll('[data-test="cad-scene"]').map((picture) => picture.attributes('data-phase'))).toEqual([
      'edge',
      'notice',
      'landed',
    ])
    // The dust of the landing stands still in the last picture.
    expect(stills.findAll('[data-test="cad-scene"]')[2]!.find('[data-test="puff"]').exists()).toBe(true)
  })

  it('prints the real numbers of a drop that the animation would shorten, with nothing to explain', async () => {
    const { host } = await openCad()
    server.use(dropAnswers(result({ hangTimeMs: 60_000, falls: true, fallMs: 200_000 })))

    await drop(host)

    expect(host.find('[data-test="cad-stills"]').text()).toContain('The worker holds it for 60 s.')
    expect(host.find('[data-test="cad-stills"]').text()).toContain('It falls for 200 s and lands.')
    expect(host.find('[data-test="cad-shortened"]').exists()).toBe(false)
  })
})

describe('the page while a scenario plays', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] })
  })

  it('hangs for eight seconds with hang-time, and marks what changed between two polls', async () => {
    const { host, frames } = await openMovingCad()
    const dials = host.find('[data-test="cad-dials"]')
    const worker = host.find('[data-test="cad-worker"]')
    const physics = host.find('[data-test="cad-physics"]')
    expect(fact(dials, 'job.suspend.hangTimeMs').attributes('data-marked')).toBeUndefined()

    await play('hang-time')

    // No reload: the dial, the worker's card and the physics card all follow the poll.
    expect(factValue(dials, 'job.suspend.hangTimeMs')).toBe('8 s')
    expect(fact(dials, 'job.suspend.hangTimeMs').attributes('data-marked')).toBe('true')
    expect(fact(dials, 'job.suspend.hangTimeMs').find('[data-test="fact-mark"]').text()).toBe('changed, was 3 s')
    expect(fact(dials, 'simulation.gravity').attributes('data-marked')).toBeUndefined()
    expect(factValue(worker, 'job.suspend.hangTimeMs')).toBe('8 s')
    expect(fact(worker, 'job.suspend.hangTimeMs').find('[data-test="fact-mark"]').text()).toBe('changed, was 3 s')
    expect(worker.find('[data-test="worker-forecast"]').text()).toContain('for 8 s, then lets go')
    expect(factValue(physics, 'physics.gravityDelayMs')).toBe('8 s')
    expect(fact(physics, 'physics.gravityDelayMs').attributes('data-marked')).toBe('true')

    await pick(host, 'anvil-100t')
    await drop(host)
    await frames.run(550 + 5000)

    // Five seconds in, the anvil still hangs: at the baseline it would be gone by now.
    expect(scene(host).attributes('data-phase')).toBe('hang')
    expect(sign(host).find('[data-test="sign-countdown"]').text()).toBe('3.0 s')

    await frames.run(3000 + 400 + 3600 + 50)
    expect(host.find('[data-test="verdict-summary"]').text()).toBe(
      'Hundred-ton anvil: anvil, 100,000 kg. Held for 8 s. Drifted off.',
    )
    // Nothing of it was shortened: eight seconds are a pleasure to watch.
    expect(host.find('[data-test="cad-shortened"]').exists()).toBe(false)
  })

  it('falls with gravity-on: speed lines on the way, a puff at the bottom', async () => {
    const { host, frames } = await openMovingCad()

    await play('gravity-on')

    const dials = host.find('[data-test="cad-dials"]')
    expect(factValue(dials, 'simulation.gravity')).toBe('9.81 m/s²')
    expect(fact(dials, 'simulation.gravity').find('[data-test="fact-note"]').text()).toBe('On: a part falls')
    expect(fact(dials, 'simulation.gravity').find('[data-test="fact-mark"]').text()).toBe('changed, was 0 m/s²')
    expect(host.find('[data-test="cad-worker"] [data-test="worker-forecast"]').text()).toContain(
      'Then gravity takes the part.',
    )

    await pick(host, 'grand-piano')
    await drop(host)
    await frames.run(550 + 3000 + 400 + 1200)

    expect(scene(host).attributes('data-phase')).toBe('fall')
    expect(scene(host).findAll('[data-test="speed-lines"] line')).toHaveLength(4)
    expect(sign(host).text()).toContain('Falling')
    expect(sign(host).find('[data-test="sign-countdown"]').text()).toBe('0.8 s')

    await frames.run(819 + 200)
    expect(scene(host).attributes('data-phase')).toBe('landed')
    expect(scene(host).findAll('[data-test="puff"] circle')).toHaveLength(5)
    expect(scene(host).find('[data-test="speed-lines"]').exists()).toBe(false)

    await frames.run(800)
    expect(sign(host).text()).toBe('Landed')
    expect(scene(host).find('[data-test="puff"]').exists()).toBe(false)
    expect(host.find('[data-test="verdict-text"]').text()).toBe(
      'The worker held it over the ledge, then let go. Gravity did the rest.',
    )
    expect(host.find('[data-test="verdict-summary"]').text()).toBe(
      'Grand piano: piano, 480 kg. Held for 3 s. Fell in 2.02 s.',
    )
  })

  it('keeps the verdict of a drop when the scenario is put back, and changes the next one', async () => {
    const { host } = await openCad()
    // The scenario holds for twelve seconds here, so the test need not wait its minute and a half.
    mockHooks().setHold(12)
    await play('gravity-on')
    await drop(host)
    expect(host.find('[data-test="verdict-text"]').text()).toContain('Gravity did the rest.')

    // The hold of the scenario ends, and the stage is put back.
    vi.setSystemTime(Date.now() + 20_000)
    await poll()

    expect(factValue(host.find('[data-test="cad-dials"]'), 'simulation.gravity')).toBe('0 m/s²')
    expect(host.find('[data-test="verdict-text"]').text()).toContain('Gravity did the rest.')

    await drop(host)
    expect(host.find('[data-test="verdict-text"]').text()).toContain('Nothing pulled, so it drifted off.')
    expect(dropRows(host).map((row) => row.find('[data-test="drop-outcome"]').text())).toEqual([
      'Held for 3 s · Drifted off',
      'Held for 3 s · Fell in 2.02 s',
    ])
  })
})

describe('how the scene is drawn', () => {
  it('draws the cel-shaded cartoon with ink around every shape, as the tenant asks', async () => {
    const { host } = await openCad()

    expect(scene(host).attributes('data-cel')).toBe('true')
    expect(scene(host).attributes('data-outlines')).toBe('true')
    expect(scene(host).classes()).toContain('cad-scene-outlined')
    expect(scene(host).find('.mesa-shade').exists()).toBe(true)
    expect(scene(host).find('[data-test="scene-part"] .cad-part').classes()).toContain('cad-part-outlined')
  })

  it('draws no outlines and no shade when the configuration takes them away', async () => {
    server.use(
      tenantsWith((tenant) => {
        tenant.settings.rendering.outlines = false
        tenant.settings.rendering.style = 'wireframe'
      }),
    )
    const { host } = await openCad()

    expect(scene(host).attributes('data-cel')).toBe('false')
    expect(scene(host).classes()).not.toContain('cad-scene-outlined')
    expect(scene(host).find('.mesa-shade').exists()).toBe(false)
    expect(scene(host).find('[data-test="scene-part"] .cad-part').classes()).not.toContain('cad-part-outlined')
    expect(picker(host).find('.cad-part').classes()).not.toContain('cad-part-outlined')
    expect(host.find('[data-test="drawn-line"]').text()).toBe(
      'plain (this page draws only cel-shaded, and the style is "wireframe"), without outlines, with speed lines',
    )
  })

  it('draws the speed lines of a fall only when the answer says so', async () => {
    const { host, frames } = await openMovingCad()
    server.use(
      dropAnswers(
        result({ falls: true, fallMs: 2019, drawing: { style: 'cel-shaded', outlines: true, speedLines: false } }),
      ),
    )

    await drop(host)
    await frames.run(550 + 3000 + 400 + 1200)

    expect(scene(host).attributes('data-phase')).toBe('fall')
    expect(scene(host).attributes('data-speed-lines')).toBe('false')
    expect(scene(host).find('[data-test="speed-lines"]').exists()).toBe(false)
  })

  it('draws a part it does not know as a crate, under its own name', async () => {
    server.use(
      tenantsWith((tenant) => {
        tenant.settings.catalogParts = ['rubber-chicken', 'safe']
      }),
    )
    const { host } = await openCad()

    expect(
      picker(host)
        .findAll('label')
        .map((card) => card.find('[data-test="part-label"]').text()),
    ).toEqual(['rubber-chicken', 'Safe'])
    expect(scene(host).find('[data-test="scene-part"] [data-drawing="crate"]').exists()).toBe(true)
  })
})

describe('the cards beside the scene', () => {
  it('shows the job of the worker: what it scans for, from which weight, how often, and for how long it holds', async () => {
    const { host } = await openCad()
    const worker = host.find('[data-test="cad-worker"]')

    expect(worker.find('h3').text()).toBe('The worker')
    expect(worker.find('[data-test="worker-forecast"]').text()).toBe(
      'The worker holds an anvil, piano, safe or boulder of 100 kg or more for 3 s, then lets go. Then the part drifts off, because nothing pulls.',
    )
    expect(worker.findAll('[data-test="scan-kind"]').map((kind) => kind.text())).toEqual([
      'anvil',
      'piano',
      'safe',
      'boulder',
    ])
    expect(factValue(worker, 'job.scan.minWeightKg')).toBe('100 kg')
    expect(factValue(worker, 'job.scan.intervalSeconds')).toBe('2 s')
    expect(factValue(worker, 'job.suspend.hangTimeMs')).toBe('3 s')
    expect(factValue(worker, 'job.suspend.until')).toBe('user_looked_down')
    expect(factValue(worker, 'job.onTimeout')).toBe('let-go')
    expect(paths(worker)).toEqual([
      'job.scan.objects',
      'job.suspend.hangTimeMs',
      'job.scan.minWeightKg',
      'job.scan.intervalSeconds',
      'job.suspend.until',
      'job.onTimeout',
    ])
  })

  it('shows the physics: the gravity of the simulation with its unit, the policy and the delay', async () => {
    const { host } = await openCad()
    const physics = host.find('[data-test="cad-physics"]')

    expect(factValue(physics, 'simulation.gravity')).toBe('0 m/s²')
    expect(fact(physics, 'simulation.gravity').find('[data-test="fact-note"]').text()).toBe('Off: a part drifts away')
    expect(factValue(physics, 'physics.gravity')).toBe('optional')
    expect(factValue(physics, 'physics.gravityDelayMs')).toBe('3 s')
    expect(factValue(physics, 'units')).toBe('imperial-ish')
    expect(factValue(physics, 'simulation.friction')).toBe('off')
    expect(factValue(physics, 'simulation.structuralIntegrity')).toBe('suggested')
  })

  it('shows the anvil stock against the reorder level as a meter with its numbers in words', async () => {
    const { host } = await openCad()
    const inventory = host.find('[data-test="cad-inventory"]')
    const meter = inventory.find('[data-test="stock-meter"]')

    expect(meter.attributes()).toMatchObject({
      role: 'meter',
      'aria-label': 'Anvil stock against the reorder level',
      'aria-valuemin': '0',
      'aria-valuemax': '980',
      'aria-valuenow': '980',
      'aria-valuetext': '980 t in stock, reorder at 100 t',
    })
    expect(inventory.find('[data-test="stock-fill"]').attributes('style')).toContain('width: 100%')
    expect(inventory.find('[data-test="stock-reorder"]').attributes('style')).toMatch(/left: 10\.2\d*%/)
    expect(inventory.find('[data-test="stock-verdict"]').text()).toBe('Well stocked. Nobody orders anvils today.')
    expect(factValue(inventory, 'inventory.anvilStockTons')).toBe('980 t')
    expect(factValue(inventory, 'inventory.reorderAtTons')).toBe('100 t')
  })

  it('says in words when the stock is at its reorder level', async () => {
    server.use(
      tenantsWith((tenant) => {
        tenant.settings.inventory.anvilStockTons = 60
      }),
    )
    const { host } = await openCad()
    const inventory = host.find('[data-test="cad-inventory"]')

    expect(inventory.find('[data-test="stock-verdict"]').text()).toBe('At the reorder level. Time to order anvils.')
    expect(inventory.find('[data-test="stock-fill"]').attributes('style')).toContain('width: 60%')
    expect(inventory.find('[data-test="stock-meter"]').attributes('aria-valuemax')).toBe('100')
  })

  it('shows the safety gear, each piece with its name', async () => {
    const { host } = await openCad()
    const safety = host.find('[data-test="cad-safety"]')

    expect(factValue(safety, 'safety.hazardLevel')).toBe('extreme')
    expect(safety.findAll('[data-test="safety-gear"] li').map((gear) => gear.text())).toEqual([
      'helmet',
      'umbrella',
      'parachute',
      "tiny 'help' sign",
    ])
  })

  it('says what is missing when the configuration has no such part', async () => {
    server.use(
      tenantsWith((tenant) => {
        delete tenant.settings.job
        delete tenant.settings.simulation
        delete tenant.settings.physics
        delete tenant.settings.units
        delete tenant.settings.inventory
        delete tenant.settings.safety
        delete tenant.settings.rendering
      }),
    )
    const { host } = await openCad()
    const dials = host.find('[data-test="cad-dials"]')

    expect(host.find('[data-test="worker-missing"]').text()).toBe(
      'LooneyCAD has not read the JobInstance of the worker. Until it does, nobody holds anything over this ledge.',
    )
    expect(host.find('[data-test="physics-missing"]').exists()).toBe(true)
    expect(host.find('[data-test="inventory-missing"]').exists()).toBe(true)
    expect(host.find('[data-test="safety-missing"]').exists()).toBe(true)
    expect(factValue(dials, 'simulation.gravity')).toBe('not set')
    expect(fact(dials, 'simulation.gravity').find('[data-test="fact-note"]').text()).toBe('Not set: a part drifts away')
    expect(factValue(dials, 'job.suspend.hangTimeMs')).toBe('not set')
    expect(fact(dials, 'job.suspend.hangTimeMs').find('[data-test="fact-note"]').text()).toBe(
      'The worker has no hang time',
    )
    expect(host.find('[data-test="drawn-line"]').text()).toBe(
      'plain (the tenant names no style), without outlines, without speed lines',
    )
    // The page is still the page: a schema that makes every such member optional does not disagree.
    expect(host.find('[data-test="mismatch"]').exists()).toBe(false)
    expect(dropButton(host).exists()).toBe(true)
  })
})

describe('what the application says in place of a result', () => {
  it('says that a call failed, and leaves the ledge as it was', async () => {
    const { host } = await openCad()
    server.use(http.post(drops, () => HttpResponse.error()))

    await drop(host)

    expect(notice(host).attributes('data-kind')).toBe('failed')
    // The notice comes into the page with its text, so it is no live region: the page says the answer itself.
    expect(notice(host).element.closest('[aria-live], [role="status"], [role="log"], [role="alert"]')).toBeNull()
    expect(spoken()).toEqual(['That did not work. LooneyCAD cannot be reached.'])
    expect(scene(host).attributes('data-phase')).toBe('idle')
    expect(host.find('[data-test="verdict-empty"]').exists()).toBe(true)
    expect(dropRows(host)).toHaveLength(0)
    expect(dropButton(host).attributes('aria-disabled')).toBeUndefined()
  })

  it('shows a platform that does not answer as the application words it', async () => {
    const { host } = await openCad()
    mockHooks().appDown('cad')

    await drop(host)

    expect(notice(host).attributes('data-kind')).toBe('failed')
    expect(notice(host).text()).toContain('The platform did not answer.')
  })

  it('shows a part that the application no longer takes, in its own sentence', async () => {
    // The page still offers a part that left the catalog since its last poll.
    server.use(
      tenantsWith((tenant) => {
        tenant.settings.catalogParts = ['rubber-chicken']
      }),
    )
    const { host } = await openCad()

    await drop(host)

    expect(notice(host).attributes('data-kind')).toBe('invalid')
    expect(notice(host).text()).toContain("A simulation takes a part: one of catalogParts of this tenant's settings.")
    expect(host.find('[data-test="verdict-empty"]').exists()).toBe(true)
  })

  it('shows a refusal as the answer of the application, not as an error', async () => {
    const { host } = await openCad()
    server.use(
      http.post(drops, () =>
        HttpResponse.json({
          outcome: 'Refused',
          reason: 'The ledge is closed for repainting.',
          state: { startedAt: null, simulations: [] },
          now: new Date().toISOString(),
        }),
      ),
    )

    await drop(host)

    expect(notice(host).attributes('data-kind')).toBe('refused')
    expect(notice(host).text()).toContain('The ledge is closed for repainting.')
    expect(spoken()).toEqual(['The configuration says no. The ledge is closed for repainting.'])
    expect(scene(host).attributes('data-phase')).toBe('idle')
  })

  it('leaves a drop that was done to the verdict under the scene, which is a region of its own', async () => {
    const { host } = await openCad()

    await drop(host)

    expect(host.find('[data-test="verdict-text"]').exists()).toBe(true)
    expect(verdict(host).find('[role="status"]').exists()).toBe(true)
    // Said once, by the verdict: the region of the layout stays silent.
    expect(spoken()).toEqual([])
  })

  it('takes the verdict of the drop before off the page when the next one fails', async () => {
    const { host } = await openCad()
    await drop(host)
    expect(host.find('[data-test="verdict-text"]').exists()).toBe(true)

    server.use(http.post(drops, () => HttpResponse.error()))
    await drop(host)

    expect(notice(host).attributes('data-kind')).toBe('failed')
    expect(host.find('[data-test="verdict-text"]').exists()).toBe(false)
    expect(host.find('[data-test="cad-stills"]').exists()).toBe(false)
    // The drop of before is still on the list: the application keeps it.
    expect(dropRows(host)).toHaveLength(1)
  })
})

describe('a tenant that takes no work', () => {
  it('shows what a drop would come to, and neither the picker nor the button', async () => {
    server.use(
      tenantsWith((tenant) => {
        tenant.status = 'Disabled'
      }),
    )
    const { host } = await openCad()

    expect(host.find('[data-test="tenant-inactive"]').text()).toContain('This tenant is disabled')
    expect(picker(host).exists()).toBe(false)
    expect(dropButton(host).exists()).toBe(false)

    const inactive = host.find('[data-test="cad-inactive"]')
    expect(inactive.find('h4').text()).toBe('No drops right now')
    expect(inactive.text()).toContain(
      'LooneyCAD drops nothing for this tenant while it is disabled. With this configuration it would do this:',
    )
    expect(inactive.find('[data-test="cad-forecast"]').text()).toBe(
      'The worker holds an anvil, piano, safe or boulder of 100 kg or more for 3 s, then lets go. Then the part drifts off, because nothing pulls.',
    )
    expect(inactive.findAll('li').map((part) => part.text())).toEqual([
      'One-ton anvil',
      'Ten-ton anvil',
      'Grand piano',
      'Safe',
      'Dehydrated boulder',
      'Hundred-ton anvil',
    ])
    // What there is to see stays: the scene, the dials and the cards.
    expect(scene(host).attributes('data-phase')).toBe('idle')
    expect(factValue(host.find('[data-test="cad-dials"]'), 'job.suspend.hangTimeMs')).toBe('3 s')
    expect(host.find('[data-test="cad-worker"]').exists()).toBe(true)
  })

  it('says so when the tenant stopped taking work between the poll and the drop', async () => {
    const { host } = await openCad()
    server.use(
      http.post(drops, () =>
        HttpResponse.json(
          {
            type: 'about:blank',
            title: 'Conflict',
            status: 409,
            code: 'TenantInactive',
            detail: 'This tenant is expired, so the application takes no work for it.',
            tenantStatus: 'Expired',
          },
          { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )

    await drop(host)

    expect(notice(host).attributes('data-kind')).toBe('inactive')
    expect(notice(host).text()).toContain('This tenant is expired, so the application takes no work for it.')
  })
})

describe('the page between two polls', () => {
  it('has nothing to drop for an empty catalog, and says which setting is empty', async () => {
    server.use(
      tenantsWith((tenant) => {
        tenant.settings.catalogParts = []
      }),
    )
    const { host } = await openCad()

    expect(host.find('[data-test="cad-no-parts"]').text()).toContain(
      'The catalog of this tenant is empty, so there is nothing to drop.',
    )
    expect(paths(host.find('[data-test="cad-no-parts"]'))).toEqual(['catalogParts'])
    expect(dropButton(host).exists()).toBe(false)
    expect(scene(host).find('[data-test="scene-part"]').exists()).toBe(false)
    expect(scene(host).attributes('aria-label')).toBe(
      'A mesa with a ledge. Nothing waits on the ledge, and the worker stands by.',
    )
  })

  it('does not keep a part picked that left the catalog, and marks the catalog as changed', async () => {
    const { host } = await openCad()
    await pick(host, 'safe')

    server.use(
      tenantsWith((tenant) => {
        tenant.settings.catalogParts = ['grand-piano', 'anvil-1t']
      }),
    )
    await poll()

    expect(
      picker(host)
        .findAll('label')
        .map((card) => card.attributes('data-part')),
    ).toEqual(['grand-piano', 'anvil-1t'])
    expect(partCard(host, 'grand-piano').attributes('data-picked')).toBe('true')
    expect(picker(host).find('[data-setting="catalogParts"]').attributes('data-marked')).toBe('true')
    expect(picker(host).find('[data-test="mark"]').text()).toContain('changed, was anvil-1t, anvil-10t')
  })

  it('keeps the picked part while it stays in the catalog', async () => {
    const { host } = await openCad()
    await pick(host, 'safe')

    await poll()

    expect(partCard(host, 'safe').attributes('data-picked')).toBe('true')
  })

  it('starts anew when the application forgot the visitor', async () => {
    const { host } = await openCad()
    await drop(host)
    expect(dropRows(host)).toHaveLength(1)

    mockHooks().forgetAppSessions()
    await poll()

    expect(dropRows(host)).toHaveLength(0)
    expect(host.find('[data-test="verdict-empty"]').exists()).toBe(true)
    expect(host.find('[data-test="cad-stills"]').exists()).toBe(false)
    expect(partCard(host, 'anvil-1t').find('[data-test="part-known"]').exists()).toBe(false)
  })

  it('opens the one tenant of the application, also for a key that no tenant has', async () => {
    const { host } = await openCad('/apps/cad?tenant=exe.acme.cad.rocket-skates')

    expect(host.find('[data-test="tenant-band"] h2').text()).toBe('LooneyCAD for Anvil Logistics')
    expect(host.find('[data-test="unknown-tenant"]').exists()).toBe(true)
    expect(
      host.find(`[data-test="tenant-switcher"] [data-tenant="${anvilLogistics}"]`).attributes('aria-current'),
    ).toBe('true')
    expect(dropButton(host).exists()).toBe(true)
  })
})
