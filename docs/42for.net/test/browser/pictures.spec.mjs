// The pictures of two compared recordings: the stills at the end of the steps, what differs in them and while they play,
// and the logs of a terminal. The generated videos differ in one box whose place and size are known.
import { click, filesOf, inputOf, outputOf, timelineOf, visible } from './support/recordings.mjs'
import { expect, test, timeOf } from './support/site.mjs'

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

const row = (view, index) => view.locator('#compare-steps > li').nth(index)
const found = view => view.locator('#compare-pictures')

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
    await expect(view.locator('#still-newer')).not.toHaveClass(/drawing/)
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

  test('is read by seeking where the browser cannot decode', async ({ page: view, testinySite, video }) => {
    await view.addInitScript(() => delete globalThis.VideoDecoder)
    const url = await testinySite({ cases, sets: await setsOf(video, Changed) })
    await view.goto(`${url}${Link}`)
    await expect(view.locator('#compare-steps .status')).toHaveText(['Same', 'Same', 'Picture differs', 'Same'], { timeout: 20_000 })
    await expect(row(view, 2).locator('.marks')).toHaveText(/^picture (1\.9|2|2\.1) %$/)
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

  test('nothing is marked in recordings that only ran at another pace', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await setsOf(video) })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toHaveText('The picture differs at the end of 0 of 4 steps.')
    await expect(view.locator('#compare-marks .mark')).toHaveCount(0)
    await expect(view.locator('#picture-text')).toHaveText('Nothing in the picture differs.')
  })
})

test.describe('the reading', () => {
  test('ends for a pair that the viewer chose while the one before was still read', async ({ page: view, testinySite, video }) => {
    // Each frame takes a moment longer, so the first pair is still being read.
    await view.addInitScript(() => {
      const { copyTo } = VideoFrame.prototype
      VideoFrame.prototype.copyTo = async function (...given) {
        await new Promise(done => setTimeout(done, 20))
        return copyTo.apply(this, given)
      }
    })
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

  test('says why the pictures are not compared', async ({ page: view, testinySite, video }) => {
    const [, right] = await setsOf(video)
    const url = await testinySite({ cases, sets: [setOf(older, { date: '2026-12-08', commit: '2b20650' }), right] })
    await view.goto(`${url}${Link}`)
    await expect(found(view)).toHaveText('The pictures are not compared: a video is missing.')
    await expect(view.getByLabel('It differs above')).toBeHidden()
    await expect(view.locator('#compare-picture')).toBeHidden()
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
