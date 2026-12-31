// The pictures of two compared recordings: the stills at the end of the steps, what differs in them and while they play,
// and the logs of a terminal. The generated videos differ in one box whose place and size are known.
import { click, filesOf, inputOf, outputOf, timelineOf, visible } from './support/recordings.mjs'
import { drop, expect, test, timeOf, uploadOf } from './support/site.mjs'

const steps = [
  { title: 'Open the machines', ms: 2000, events: [click('link "Machines"'), visible('heading "Machines"')] },
  { title: 'Choose a machine', ms: 2000, events: [click('row "press"'), visible('dialog "press"')] },
  { title: 'Close it', ms: 2000, events: [click('button "Close"'), visible('table')] },
]
const older = timelineOf({ steps, startedAt: '2026-12-08T10:00:00Z', commit: '2b206501ab00c2f4e8f1f1c7a4f3b2a190e8d7c6' })
const newer = timelineOf({ steps })
const setOf = (timeline, { date, commit, ...files }) => filesOf({ date, commit, timeline, input: inputOf(timeline), output: outputOf(timeline, {}), ...files })
const cases = [{ id: 12, title: 'Machines are listed' }]
const Link = '#2SP/TC-12/compare/20261224-3e91e25/20261208-2b20650'

const Menu = { x: 0, y: 0, w: 0.15, h: 0.94, color: '#d9d9f3' }
const Table = { x: 0.2, y: 0.1, w: 0.7, h: 0.1, color: '#445566' }
const Dialog = { x: 0.3, y: 0.3, w: 0.4, h: 0.4, color: '#8899aa' }
// 20 of 160 and 16 of 100 cells: 2 % of the picture.
const Changed = { x: 0.4, y: 0.4, w: 0.125, h: 0.16, color: '#112233' }

// The page and, a little after the start of the second step, its dialog, all of it as far off as the labels are.
const scenes = (offsetMs, ...boxes) => [
  { fromMs: 0, boxes: [Menu] },
  { fromMs: 1300 + offsetMs, boxes: [Menu, Table] },
  { fromMs: 3300 + offsetMs, boxes: [Menu, Table, Dialog, ...boxes] },
  { fromMs: 5300 + offsetMs, boxes: [Menu, Table] },
]

async function setsOf(video, ...boxes) {
  return [
    setOf(older, { date: '2026-12-08', commit: '2b20650', video: await video(older, scenes(-200), { offsetMs: -200 }) }),
    setOf(newer, { date: '2026-12-24', commit: '3e91e25', video: await video(newer, scenes(300, ...boxes), { offsetMs: 300 }) }),
  ]
}

// Scenes with a box that moves on with each picture of a stretch, over what is there else.
function moving(all, fromMs, toMs) {
  const times = Array.from({ length: (toMs - fromMs) / 100 }, (_, index) => fromMs + 100 * index)
  const at = ms => all.findLast(scene => scene.fromMs <= ms).boxes
  const moved = times.map((ms, index) => ({ fromMs: ms, boxes: [...at(ms), { x: 0.2 + 0.02 * (index % 20), y: 0.75, w: 0.1, h: 0.1, color: '#334455' }] }))
  return [...all.filter(scene => scene.fromMs < fromMs), ...moved, { fromMs: toMs, boxes: at(toMs) }, ...all.filter(scene => scene.fromMs > toMs)]
}

const row = (view, index) => view.locator('#compare-steps > li').nth(index)
const found = view => view.locator('#compare-pictures')

// Until both stills of a step are drawn, a click on one opens nothing. The page shows them and marks them as being drawn
// at once, so the marks say something only after the stills are there.
async function stillsAreDrawn(view) {
  await expect(view.locator('#picture-text')).toBeVisible()
  await expect(view.locator('.still.drawing')).toHaveCount(0)
}

// Each frame takes a moment longer, so the reading lasts while the test does something.
const readSlowly = view => view.addInitScript(() => {
  const { copyTo } = VideoFrame.prototype
  VideoFrame.prototype.copyTo = async function (...given) {
    await new Promise(done => setTimeout(done, 20))
    return copyTo.apply(this, given)
  }
})

// A browser without WebCodecs, which goes through the video instead.
const seekOnly = view => view.addInitScript(() => delete globalThis.VideoDecoder)

// The video with an empty element behind it, so it is as long as another one.
function padded(video, length) {
  const size = Buffer.alloc(8)
  size.writeBigUInt64BE((1n << 56n) | BigInt(length - video.length - 9))
  return Buffer.concat([video, Buffer.from([0xec]), size, Buffer.alloc(length - video.length - 9)])
}

// The video with an empty element in place of the length in its header, as a browser records one.
function withoutLength(video) {
  const at = video.indexOf(Buffer.from([0x44, 0x89, 0x01, 0, 0, 0, 0, 0, 0, 0x08]))
  return Buffer.concat([video.subarray(0, at), Buffer.from([0xec, 0x01, 0, 0, 0, 0, 0, 0, 0x09]), Buffer.alloc(9), video.subarray(at + 18)])
}

// How strongly a canvas marks the middle of a box, 0 for a hidden one.
const markAt = (locator, { x, y, w, h }) => locator.evaluate((canvas, [left, top]) => (canvas.hidden
  ? 0
  : canvas.getContext('2d').getImageData(Math.floor(left * canvas.width), Math.floor(top * canvas.height), 1, 1).data[3]), [x + w / 2, y + h / 2])

test.describe('the picture at the end of a step', () => {
  test('that differs is the word of a step in which nothing else changed', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await setsOf(video, Changed) })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toHaveText('The picture differs at the end of 1 of 4 steps.')
    await expect(view.locator('#compare-reading')).toBeHidden()
    await expect(view.locator('#compare-counts'), 'counted apart').toHaveText('4 the same.')
    await expect(view.locator('#compare-steps .status')).toHaveText(['Same', 'Same', 'Picture differs', 'Same'])
    await expect(row(view, 2).locator('.marks')).toHaveText(/^picture (1\.9|2|2\.1) %$/)

    await view.getByLabel('Changes only').check()
    await expect(view.locator('#compare-steps > li').filter({ visible: true })).toHaveCount(1)
    await view.keyboard.press('j')
    await expect(view.locator('#compare-details h2')).toContainText('Step 2 · Choose a machine Picture differs')
    await expect(view.locator('#picture-text')).toHaveText(/^(1\.9|2|2\.1) % of the picture differs\.$/)
    for (const side of ['older', 'newer']) {
      await expect.poll(() => markAt(view.locator(`#still-tint-${side}`), Changed)).toBeGreaterThan(0)
      expect(await markAt(view.locator(`#still-tint-${side}`), Table)).toBe(0)
      expect(await view.locator(`#still-picture-${side}`).evaluate(canvas => [canvas.width, canvas.height])).toEqual([640, 400])
    }

    // The still is the picture of its side: the box is dark in the newer one only.
    const shade = side => view.locator(`#still-picture-${side}`).evaluate(canvas => canvas.getContext('2d').getImageData(290, 190, 1, 1).data[0])
    expect(await shade('newer')).toBeLessThan(60)
    expect(await shade('older')).toBeGreaterThan(100)
  })

  test('counts from the share that the viewer chose, also at the next visit', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await setsOf(video, Changed) })
    await view.goto(`${url}${Link}/step-2`)
    await expect(found(view)).toContainText('1 of 4 steps')
    const threshold = view.getByLabel('It differs above')
    await threshold.fill('5')
    await threshold.press('Enter')
    await expect(found(view)).toContainText('0 of 4 steps')
    await expect(row(view, 2).locator('.status')).toHaveText('Same')
    await expect(row(view, 2).locator('.marks')).toBeHidden()
    await expect(view.locator('#picture-text')).toHaveText(/ % of the picture differs, which does not count: it is not more than 5 %\.$/)
    await expect(view.locator('#compare-marks .mark')).toHaveCount(0)

    await view.reload()
    await expect(threshold).toHaveValue('5')
    await expect(found(view)).toContainText('0 of 4 steps')
    await threshold.fill('200')
    await threshold.press('Enter')
    await expect(threshold, 'no share').toHaveValue('5')
  })

  test('is shown large, and the arrows change between the sides', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await setsOf(video, Changed) })
    await view.goto(`${url}${Link}/step-2`)
    await stillsAreDrawn(view)
    await view.getByRole('button', { name: 'Show the newer picture large' }).click()
    const dialog = view.getByRole('dialog', { name: 'Step 2 · Choose a machine' })
    await expect(dialog.getByRole('img', { name: 'Picture of the newer recording' })).toBeVisible()
    await view.keyboard.press('ArrowLeft')
    await expect(dialog.getByRole('img', { name: 'Picture of the older recording' })).toBeVisible()
    await expect(dialog.getByRole('button', { name: 'Older' })).toHaveAttribute('aria-pressed', 'true')
    expect(await markAt(view.locator('#large-tint'), Changed)).toBeGreaterThan(0)

    await view.keyboard.press('n')
    await expect(dialog, 'the steps stay').toBeVisible()
    await view.keyboard.press('Escape')
    await expect(dialog).toBeHidden()
    await expect(view.locator('#compare-steps > li.current .name')).toHaveText('Choose a machine')
  })

  test('is not shown large before it is drawn, while the one of the step before is still there', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await setsOf(video, Changed) })
    await view.goto(`${url}${Link}/step-2`)
    await stillsAreDrawn(view)
    const isOpen = await view.evaluate(() => {
      document.querySelector('#compare-steps [data-row="3"] button').click()
      document.querySelector('#still-newer').click()
      return document.querySelector('#picture-large').open
    })
    expect(isOpen).toBe(false)
    await stillsAreDrawn(view)
    await view.locator('#still-newer').click()
    await expect(view.getByRole('dialog', { name: 'Step 3 · Close it' })).toBeVisible()
  })

  test('that never settled is not compared, which the list, the count and the step say', async ({ page: view, testinySite, video }) => {
    const [left] = await setsOf(video)
    const right = setOf(newer, { date: '2026-12-24', commit: '3e91e25', video: await video(newer, moving(scenes(0), 2800, 5600)) })
    const url = await testinySite({ cases, sets: [left, right] })
    await view.goto(`${url}${Link}/step-2`)
    await expect(found(view)).toHaveText('The picture differs at the end of 0 of 3 steps; 1 more step has no settled picture.')
    await expect(row(view, 2).locator('.status')).toHaveText('Same')
    await expect(row(view, 2).locator('.marks')).toHaveText('no settled picture')
    await expect(row(view, 2).locator('.marks .muted')).toHaveCount(1)
    await expect(row(view, 1).locator('.marks')).toBeEmpty()
    await expect(view.locator('#picture-text')).toHaveText('No settled picture was found at the end of the step in the newer recording: the page was moving until the next step began.')
    await expect(view.locator('#still-of-older')).toBeVisible()
    await expect(view.locator('#still-of-newer')).toBeHidden()
  })

  test('is compared without its notification, and says so', async ({ page: view, testinySite, video }) => {
    const lines = ['- region "Notifications (F8)":', '  - list:', '    - listitem:', '      - text: Saved', '- heading "Machines" [level=2]']
    const withToast = color => scenes(0).map(scene => (scene.fromMs === 1300 ? { ...scene, boxes: [...scene.boxes, { x: 0.72, y: 0.82, w: 0.26, h: 0.1, color }] } : scene))
    const set = async (timeline, date, commit, color) => setOf(timeline, { date, commit, output: outputOf(timeline, { 1: lines }), video: await video(timeline, withToast(color)) })
    const url = await testinySite({ cases, sets: [await set(older, '2026-12-08', '2b20650', '#224422'), await set(newer, '2026-12-24', '3e91e25', '#bb7777')] })
    await view.goto(`${url}${Link}/step-1`)
    await expect(found(view)).toHaveText('The picture differs at the end of 0 of 4 steps.')
    await expect(row(view, 1).locator('.status')).toHaveText('Same')
    await expect(view.locator('#picture-text')).toHaveText('Nothing differs outside the notification, which is not compared.')
    await view.keyboard.press('n')
    await expect(view.locator('#picture-text')).toHaveText('Nothing in the picture differs.')
  })

  test('is read by seeking where the browser cannot decode, also of a page that stood still for only a moment', async ({ page: view, testinySite, video }) => {
    await seekOnly(view)
    const [left] = await setsOf(video)
    const right = setOf(newer, { date: '2026-12-24', commit: '3e91e25', video: await video(newer, moving(scenes(0, Changed), 3300, 4900)) })
    const url = await testinySite({ cases, sets: [left, right] })
    await view.goto(`${url}${Link}`)
    await expect(view.locator('#compare-steps .status')).toHaveText(['Same', 'Same', 'Picture differs', 'Same'], { timeout: 20_000 })
    await expect(row(view, 2).locator('.marks')).toHaveText(/^picture (1\.9|2|2\.1) %$/)
  })

  test('is found by seeking just before a reload, by a clock that starts with the first picture of a label', async ({ page: view, testinySite, video }) => {
    // The page goes white for a reload that the next step does not list. The only label is far from the ends of the
    // steps, where a video that seeks is read more coarsely, and it is the clock of the video.
    await seekOnly(view)
    const reloaded = [
      { title: 'Choose a machine', ms: 4000, events: [visible('table'), visible('heading "Machines"'), click('row "press"'), visible('dialog "press"')] },
      { title: 'Reload', ms: 2000, events: [visible('table')] },
    ]
    const set = async (date, commit) => {
      const timeline = timelineOf({ steps: reloaded })
      const at = [{ fromMs: 0, boxes: [Menu, Table] }, { fromMs: 5100, boxes: [] }, { fromMs: 5600, boxes: [Menu, Table] }]
      return setOf(timeline, { date, commit, video: await video(timeline, at, { offsetMs: 80 }) })
    }
    const url = await testinySite({ cases, sets: [await set('2026-12-08', '2b20650'), await set('2026-12-24', '3e91e25')] })
    await view.goto(`${url}${Link}/step-1`)
    await expect(found(view)).toHaveText('The picture differs at the end of 0 of 3 steps.', { timeout: 20_000 })
    await expect(view.locator('#picture-text')).toHaveText('Nothing in the picture differs.')
  })
})

test.describe('while they play', () => {
  test('what differs is marked on the time line and over both videos', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await setsOf(video, Changed) })
    await view.goto(`${url}${Link}/step-1`)
    await expect(view.locator('#compare-marks .mark')).toHaveCount(1)
    const [mark, segment] = await Promise.all([view.locator('#compare-marks .mark').boundingBox(), view.locator('#compare-segments [data-row="2"]').boundingBox()])
    expect(mark.x).toBeGreaterThanOrEqual(segment.x - 1)
    expect(mark.x + mark.width).toBeLessThanOrEqual(segment.x + segment.width + 1)
    expect(mark.width).toBeGreaterThan(segment.width / 2)

    const tints = ['older', 'newer'].map(side => view.locator(`#tint-${side}`))
    await expect(tints[0]).toBeHidden()
    await view.keyboard.press(' ')
    for (const tint of tints) {
      await expect.poll(() => markAt(tint, Changed)).toBeGreaterThan(0)
      expect(await markAt(tint, Table)).toBe(0)
    }

    await view.keyboard.press(' ')
    await view.getByLabel('Mark what differs in the picture').uncheck()
    await expect(tints[0]).toBeHidden()
    await expect(tints[1]).toBeHidden()
    await view.getByLabel('Mark what differs in the picture').check()
    await expect(tints[1]).toBeVisible()

    await view.keyboard.press('p')
    await expect.poll(() => timeOf(view.locator('#video-older'))).toBeCloseTo(1000, -1)
    await expect(tints[0], 'nothing differs there').toBeHidden()
  })

  test('the marks over the videos are those of the step on the screen, also when the videos stand still', async ({ page: view, testinySite, video }) => {
    // Both videos are ahead of their timelines: at the end of the first step they already show the second one, whose
    // page differs from its start on.
    await readSlowly(view)
    const ahead = (...boxes) => [{ fromMs: 0, boxes: [Menu] }, { fromMs: 2800, boxes: [Menu, Table, ...boxes] }, { fromMs: 4800, boxes: [Menu] }]
    const set = async (timeline, date, commit, ...boxes) => setOf(timeline, { date, commit, video: await video(timeline, ahead(...boxes), { offsetMs: -300 }) })
    const url = await testinySite({ cases, sets: [await set(older, '2026-12-08', '2b20650'), await set(newer, '2026-12-24', '3e91e25', Changed)] })
    await view.goto(`${url}${Link}/step-2`)
    await expect(found(view)).toContainText('1 of 4 steps')
    await expect(view.locator('#compare-marks .mark')).toHaveCount(1)
    const tints = ['older', 'newer'].map(side => view.locator(`#tint-${side}`))
    for (const tint of tints) {
      await expect.poll(() => markAt(tint, Changed), 'without a move after the reading').toBeGreaterThan(0)
    }

    for (let count = 0; count < 3; count++) {
      await view.keyboard.press(',')
    }

    await expect(view.locator('#compare-steps > li.current .name')).toHaveText('Open the machines')
    for (const [index, side] of ['older', 'newer'].entries()) {
      await expect.poll(() => timeOf(view.locator(`#video-${side}`))).toBeCloseTo(2880, -1)
      await expect(tints[index], 'the step on the screen has no change').toBeHidden()
    }

    await view.getByLabel('Play together').uncheck()
    for (const tint of tints) {
      await expect(tint, 'on its own each video is where it is').toBeVisible()
    }
  })

  test('the marks stay where a step begins while both videos still show the end of the one before', async ({ page: view, testinySite, video }) => {
    const behind = (...boxes) => [{ fromMs: 0, boxes: [Menu] }, { fromMs: 1600, boxes: [Menu, Table, ...boxes] }]
    const set = async (timeline, date, commit, ...boxes) => setOf(timeline, { date, commit, video: await video(timeline, behind(...boxes), { offsetMs: 300 }) })
    const url = await testinySite({ cases, sets: [await set(older, '2026-12-08', '2b20650'), await set(newer, '2026-12-24', '3e91e25', Changed)] })
    await view.goto(`${url}${Link}/step-2`)
    await expect(found(view)).toContainText('3 of 4 steps')
    for (const side of ['older', 'newer']) {
      await expect.poll(() => markAt(view.locator(`#tint-${side}`), Changed), side).toBeGreaterThan(0)
    }
  })

  test('both videos are marked where a step begins that only one of them shows already', async ({ page: view, testinySite, video }) => {
    const from = (offsetMs, ...boxes) => [{ fromMs: 0, boxes: [Menu] }, { fromMs: 1300 + offsetMs, boxes: [Menu, Table, ...boxes] }]
    for (const offsetMs of [-300, 300]) {
      const url = await testinySite({ cases, sets: [
        setOf(older, { date: '2026-12-08', commit: '2b20650', video: await video(older, from(offsetMs), { offsetMs }) }),
        setOf(newer, { date: '2026-12-24', commit: '3e91e25', video: await video(newer, from(-offsetMs, Changed), { offsetMs: -offsetMs }) }),
      ] })
      await view.goto(`${url}${Link}/step-2`)
      await expect(found(view)).toContainText('3 of 4 steps')
      for (const side of ['older', 'newer']) {
        await expect.poll(() => markAt(view.locator(`#tint-${side}`), Changed), `${side}, ${offsetMs} ms`).toBeGreaterThan(0)
      }
    }
  })

  test('nothing is marked in recordings that only ran at another pace', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await setsOf(video) })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toHaveText('The picture differs at the end of 0 of 4 steps.')
    await expect(view.locator('#compare-marks .mark')).toHaveCount(0)
    await expect(view.locator('#picture-text')).toHaveText('Nothing in the picture differs.')
  })

  test('strong colours are the same ones where only one of the videos can be decoded', async ({ page: view, testinySite, video }) => {
    await view.addInitScript(() => {
      const ask = VideoDecoder.isConfigSupported.bind(VideoDecoder)
      let asked = 0
      VideoDecoder.isConfigSupported = async config => (++asked === 1 ? ask(config) : { supported: false })
      globalThis.askedDecoder = () => asked
    })
    const colored = [{ fromMs: 0, color: '#00ff00', boxes: ['#ff0000', '#0000ff', '#00ffff', '#ff00ff'].map((color, index) => ({ x: index / 5, y: 0, w: 0.2, h: 0.9, color })) }]
    const url = await testinySite({ cases, sets: [
      setOf(older, { date: '2026-12-08', commit: '2b20650', video: await video(older, colored, { labels: false }) }),
      setOf(newer, { date: '2026-12-24', commit: '3e91e25', video: await video(newer, colored, { labels: false }) }),
    ] })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toHaveText('The picture differs at the end of 0 of 4 steps.', { timeout: 20_000 })
    expect(await view.evaluate(() => globalThis.askedDecoder())).toBe(2)
  })
})

test.describe('the reading', () => {
  test('ends for a pair that the viewer chose while the one before was still read', async ({ page: view, testinySite, video }) => {
    await readSlowly(view)
    const [left, right] = await setsOf(video, Changed)
    const oldest = setOf({ ...older, run: { ...older.run, startedAt: '2026-12-01T10:00:00Z', commit: 'a'.repeat(40) } }, { date: '2026-12-01', commit: 'aaaaaaa', video: await video(newer, scenes(300, Changed), { offsetMs: 300 }) })
    const url = await testinySite({ cases, sets: [oldest, left, right] })
    await view.goto(`${url}${Link}`)
    await expect(view.getByRole('progressbar', { name: 'Reading the pictures' })).toBeVisible()
    await view.locator('#choose-older').selectOption('20261201-aaaaaaa')
    await expect(found(view)).toHaveText('The picture differs at the end of 0 of 4 steps.')
    await view.locator('#choose-older').selectOption('20261208-2b20650')
    await expect(found(view)).toHaveText('The picture differs at the end of 1 of 4 steps.')
  })

  test('says once that it reads, not with every picture', async ({ page: view, testinySite, video }) => {
    await view.addInitScript(() => document.addEventListener('DOMContentLoaded', () => {
      globalThis.told = []
      new MutationObserver(changes => globalThis.told.push(...changes.flatMap(({ addedNodes }) => [...addedNodes].map(node => node.textContent)))).observe(document.querySelector('#compare-pictures'), { childList: true })
    }))
    const url = await testinySite({ cases, sets: await setsOf(video) })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toContainText('of 4 steps')
    expect((await view.evaluate(() => globalThis.told)).filter(text => text)).toEqual(['Reading the pictures…', 'The picture differs at the end of 0 of 4 steps.'])
  })

  test('ends at once and for good with a video that cannot be read', async ({ page: view, testinySite, video }) => {
    await readSlowly(view)
    const [, right] = await setsOf(video)
    const broken = (await video(older, scenes(-200), { offsetMs: -200 })).subarray(0, 300)
    const url = await testinySite({ cases, sets: [setOf(older, { date: '2026-12-08', commit: '2b20650', video: broken }), right] })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toHaveText('The pictures are not compared: the older video cannot be read.')
    // The other video would still be read for a second.
    await view.waitForTimeout(300)
    await expect(found(view)).toHaveText('The pictures are not compared: the older video cannot be read.')
    await expect(view.locator('#compare-reading')).toBeHidden()
  })

  test('goes on by seeking at once when the decoder fails', async ({ page: view, testinySite, video }) => {
    await view.addInitScript(() => {
      // A decoder that takes no more, fails and says nothing any more; a wait for it would last longer than the test.
      const { setTimeout: later } = globalThis
      globalThis.setTimeout = (act, ms, ...given) => later(act, ms === 10_000 ? 120_000 : ms, ...given)
      globalThis.VideoDecoder = class extends EventTarget {
        static isConfigSupported = async () => ({ supported: true })
        decodeQueueSize = 100
        state = 'configured'
        constructor({ error }) {
          super()
          this.fail = () => {
            this.state = 'closed'
            error(new DOMException('It cannot be decoded.', 'EncodingError'))
          }
        }

        configure() {}

        decode() {
          later(this.fail, 20)
        }
      }
    })
    const url = await testinySite({ cases, sets: await setsOf(video, Changed) })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toHaveText('The picture differs at the end of 1 of 4 steps.', { timeout: 20_000 })
  })

  test('takes no picture of a video before the video shows it', async ({ page: view, testinySite, video }) => {
    await seekOnly(view)
    await view.addInitScript(() => {
      // The page asks when a picture is shown; the time after which it no longer waits for that is longer than the test.
      const { setTimeout: later } = globalThis
      globalThis.setTimeout = (act, ms, ...given) => later(act, ms === 250 ? 120_000 : ms, ...given)
      const waiting = new WeakSet()
      globalThis.drawn = { late: 0, early: 0 }
      const { requestVideoFrameCallback } = HTMLVideoElement.prototype
      HTMLVideoElement.prototype.requestVideoFrameCallback = function (act) {
        return requestVideoFrameCallback.call(this, (...given) => {
          waiting.delete(this)
          act(...given)
        })
      }
      const time = Object.getOwnPropertyDescriptor(HTMLMediaElement.prototype, 'currentTime')
      Object.defineProperty(HTMLMediaElement.prototype, 'currentTime', {
        ...time,
        set(value) {
          waiting.add(this)
          time.set.call(this, value)
        },
      })
      const { drawImage } = CanvasRenderingContext2D.prototype
      CanvasRenderingContext2D.prototype.drawImage = function (source, ...given) {
        globalThis.drawn[waiting.has(source) ? 'early' : 'late']++
        return drawImage.call(this, source, ...given)
      }
    })
    const url = await testinySite({ cases, sets: await setsOf(video, Changed) })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toHaveText('The picture differs at the end of 1 of 4 steps.', { timeout: 20_000 })
    const { late, early } = await view.evaluate(() => globalThis.drawn)
    expect(early).toBe(0)
    expect(late).toBeGreaterThan(100)
  })

  test('knows the length of a video whose header tells none, also by seeking', async ({ page: view, testinySite, video }) => {
    await seekOnly(view)
    const [left, right] = [await video(older, scenes(-200), { offsetMs: -200 }), await video(newer, scenes(300, Changed), { offsetMs: 300 })].map(withoutLength)
    const url = await testinySite({ cases, sets: [setOf(older, { date: '2026-12-08', commit: '2b20650', video: left }), setOf(newer, { date: '2026-12-24', commit: '3e91e25', video: right })] })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toHaveText('The picture differs at the end of 1 of 4 steps.', { timeout: 20_000 })
  })

  test('is done again for another file of the same name and size', async ({ page: view, publicPage, video }) => {
    const left = await video(older, scenes(-200), { offsetMs: -200 })
    const rights = [await video(newer, scenes(300), { offsetMs: 300 }), await video(newer, scenes(300, Changed), { offsetMs: 300 })]
    const length = Math.max(...rights.map(item => item.length)) + 100
    await view.goto(publicPage)
    for (const [index, right] of rights.entries()) {
      await drop(view, uploadOf(setOf(older, { date: '2026-12-08', commit: '2b20650', video: left }), setOf(newer, { date: '2026-12-24', commit: '3e91e25', video: padded(right, length) })))
      await view.getByRole('button', { name: 'Compare', exact: true }).click()
      await expect(found(view)).toHaveText(`The picture differs at the end of ${index} of 4 steps.`)
    }
  })

  for (const [way, prepare] of [['decodes', () => {}], ['seeks', seekOnly]]) {
    test(`compares nothing after the end of a video that was cut, in a browser that ${way}`, async ({ page: view, testinySite, video }) => {
      await prepare(view)
      const [left] = await setsOf(video)
      const whole = await video(newer, scenes(300), { offsetMs: 300 })
      const url = await testinySite({ cases, sets: [left, setOf(newer, { date: '2026-12-24', commit: '3e91e25', video: whole.subarray(0, whole.length / 2) })] })
      await view.goto(`${url}${Link}/step-3`)
      await expect(found(view)).toContainText('no settled picture', { timeout: 20_000 })
      await expect(view.locator('#picture-text')).toHaveText('The video ends before the step does in the newer recording.')
      await expect(view.locator('#compare-marks .mark')).toHaveCount(0)
    })
  }

  test('leaves no wait behind when the viewer goes on while stills are drawn', async ({ page: view, testinySite, video }) => {
    await view.clock.install()
    const url = await testinySite({ cases, sets: await setsOf(video, Changed) })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toContainText('of 4 steps')
    await view.evaluate(() => {
      for (const row of [1, 2, 3]) {
        document.querySelector(`#compare-steps [data-row="${row}"] button`).click()
      }

      location.hash = '#2SP/TC-12'
    })
    await expect(view.locator('#compare-steps')).toBeHidden()
    // A wait for the video would end now, as an error that nobody handles.
    await view.clock.fastForward(11_000)
    await expect(view.locator('#compare-steps')).toBeHidden()
  })

  test('says why the pictures are not compared', async ({ page: view, testinySite, video }) => {
    const [, right] = await setsOf(video)
    const url = await testinySite({ cases, sets: [setOf(older, { date: '2026-12-08', commit: '2b20650' }), right] })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toHaveText('The pictures are not compared: a video is missing.')
    await expect(view.getByLabel('It differs above')).toBeHidden()
    await expect(view.locator('#compare-picture')).toBeHidden()

    // The video of a recording whose steps only its output model has shows them at times that nobody knows.
    const bare = { ...newer, steps: [] }
    const modelled = await testinySite({ cases, sets: [
      setOf(older, { date: '2026-12-08', commit: '2b20650', video: await video(older, scenes(0)) }),
      setOf(bare, { date: '2026-12-24', commit: '3e91e25', output: outputOf(newer, {}), video: await video(newer, scenes(0)) }),
    ] })
    await view.goto(`${modelled}${Link}`)
    await expect(found(view)).toHaveText('The pictures are not compared: without the steps of a timeline it is not known where they are on a video.')
    await expect(row(view, 0).locator('.marks')).toBeEmpty()
  })

  test('is left out for a terminal, whose logs stand side by side', async ({ page: view, testinySite, video }) => {
    const run = text => [{ ...click('the terminal'), name: 'run', text }]
    const terminal = commands => timelineOf({ preparation: { ms: 0, events: [] }, steps: commands.map(command => ({ title: command, events: run(command) })) })
    const [first, second] = [terminal(['sform --version']), terminal(['sform --version', 'sform --help'])]
    const url = await testinySite({ cases, sets: [
      filesOf({ date: '2026-12-08', commit: '2b20650', timeline: first, log: '$ sform --version\n1.0.3', video: await video(first, scenes(0)) }),
      filesOf({ date: '2026-12-24', commit: '3e91e25', timeline: second, log: '$ sform --version\n1.0.4', video: await video(second, scenes(0)) }),
    ] })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toContainText('a terminal scrolls')
    await expect(view.getByLabel('Log of the older recording')).toHaveText('$ sform --version\n1.0.3')
    await expect(view.getByLabel('Log of the newer recording')).toHaveText('$ sform --version\n1.0.4')
  })
})
