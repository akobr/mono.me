// The comparison of two recordings: from a link, from the helper's list, from the player and from dropped files, how it
// is read and played, and what it says when something is missing.
import { click, damaged, fill, filesOf, hasText, inputOf, outputOf, timelineOf, visible } from './support/recordings.mjs'
import { drop, dropFolders, expect, test, timeOf, uploadOf } from './support/site.mjs'

const Open = { title: 'Open the machines', expected: 'The list shows them.', events: [click('link "Machines"'), visible('heading "Machines"')] }
const create = (name, expected) => ({ title: 'Create a machine', expected, ms: 1500, events: [fill('textbox "Name"', name), click('button "Save"'), hasText('row 1', name)] })
const remove = text => ({ title: 'Delete the machine', expected: 'It is gone.', events: [click('button "Delete"'), visible(`text "${text}"`)] })
const Kind = { title: 'Choose the kind', expected: 'Its fields appear.', events: [click('radio "Press"'), visible('group "Press"')] }

const older = timelineOf({
  steps: [Open, create('press-1', 'It is in the list.'), remove('No machines')],
  startedAt: '2026-12-08T10:00:00Z',
  commit: '2b206501ab00c2f4e8f1f1c7a4f3b2a190e8d7c6',
  runId: '20261208-100000-cd34',
})
const newer = timelineOf({ steps: [Open, Kind, create('press-2', 'It is the first of the list.'), remove('No machines yet')], pullRequest: '287', branch: 'feat/kinds', sourceHash: 'sha256:2222' })
const page = (...lines) => ['- main:', '  - heading "Machines" [level=1]', ...lines]
const olderPages = { 1: page('  - button "New"'), 2: page('  - button "New"', '  - row "press"'), 3: page('  - button "New"', '  - table', '  - text: No machines') }
const newerPages = { 1: page('  - button "New machine"'), 2: page('  - group "Press"'), 3: page('  - button "New machine"', '  - row "press"'), 4: page('  - button "New machine"', '  - table', '  - text: No machines yet') }

const setOf = (timeline, pages, { date, commit, ...files }) => filesOf({ date, commit, timeline, input: inputOf(timeline), output: outputOf(timeline, pages), ...files })
const olderSet = (files = {}) => setOf(older, olderPages, { date: '2026-12-08', commit: '2b20650', ...files })
const newerSet = (files = {}) => setOf(newer, newerPages, { date: '2026-12-24', commit: '3e91e25', ...files })
const cases = [{ id: 12, title: 'Machines are listed' }]
const colors = timeline => [{ fromMs: 0, color: '#ffffff' }, ...timeline.steps.map(({ startMs }, index) => ({ fromMs: startMs, color: ['#ccddff', '#ddffcc', '#ffddcc', '#eeccff'][index] }))]
const withVideos = async (video, { left = {}, right = {} } = {}) => [olderSet({ video: await video(older, colors(older)), ...left }), newerSet({ video: await video(newer, colors(newer)), ...right })]

const rows = view => view.locator('#compare-steps > li')
const current = view => view.locator('#compare-steps > li.current .name')
const details = view => view.locator('#compare-details')
const hash = view => new URL(view.url()).hash
const Link = '#2SP/TC-12/compare/20261224-3e91e25/20261208-2b20650'

test.describe('what changed', () => {
  test('a link to a case compares its newest recording with the one before', async ({ page: view, testinySite }) => {
    const url = await testinySite({ cases, sets: [olderSet(), newerSet()] })
    await view.goto(`${url}#2SP/TC-12/compare`)

    await expect(view.locator('#compare-title')).toHaveText('Machines are listed')
    await expect(view.locator('#compare-guess')).toContainText('The page chose the older recording')
    await expect(view.locator('#compare-counts')).toHaveText('3 changed, 1 new, 1 the same.')
    await expect(rows(view).locator('.status')).toHaveText(['Same', 'Changed', 'New', 'Changed', 'Changed'])
    await expect(rows(view).locator('.number')).toHaveText(['·', '1', '2', '2 → 3', '3 → 4'])
    await expect(view.locator('#compare-given')).toContainText('Both tests were given the same. The code of the test changed.')
    await expect(view.locator('#facts-newer')).toContainText('Pull request #287')
    await expect(view.locator('#compare-chips a', { hasText: 'Commits 2b20650…3e91e25' })).toHaveAttribute('href', /\/compare\/2b20650\w{33}\.\.\.3e91e25\w{33}$/)
    expect(hash(view), 'a link to the newest stays one').toBe('#2SP/TC-12/compare')
  })

  test('the differences of the step on the screen, and the raw text of both sides', async ({ page: view, testinySite }) => {
    const url = await testinySite({ cases, sets: [olderSet(), newerSet()] })
    await view.goto(`${url}${Link}/step-3`)

    await expect(current(view)).toHaveText('Create a machine')
    await expect(view.locator('#compare-guess')).toBeHidden()
    await expect(details(view).getByRole('heading', { level: 2 })).toContainText('Step 2 → 3 · Create a machine')
    await expect(details(view).locator('ins').first()).toHaveText('the first of ')
    const changed = details(view).locator('.event-change.changed')
    await expect(changed).toHaveCount(2)
    await expect(changed.nth(0)).toContainText('other test data')
    await expect(changed.nth(1)).toContainText('follows from other test data')
    await expect(details(view)).toContainText('1 change as in step 1')

    await expect(changed.nth(0).locator('.raw')).toBeHidden()
    await changed.nth(0).locator('summary').click()
    await expect(changed.nth(0).locator('.raw dd')).toHaveText(['fill textbox "Name" with "press-1"', 'fill textbox "Name" with "press-2"'])

    await rows(view).nth(1).click()
    await expect(details(view).locator('.block')).toContainText('also in step 3 and step 4')
    await expect(details(view).locator('.line.removed')).toHaveText(/− {3}- button "New"/)
    await expect(details(view).locator('.line.added')).toHaveText(/\+ {3}- button "New machine"/)
  })

  test('a step that only one recording has shows what happens in it', async ({ page: view, testinySite }) => {
    const url = await testinySite({ cases, sets: [olderSet(), newerSet()] })
    await view.goto(`${url}${Link}/step-2`)
    await expect(details(view)).toContainText('Only the newer recording has this step.')
    await expect(details(view)).toContainText('click radio "Press"')
    await expect(view.locator('#told-older'), 'one text in the place of the video').toHaveText('This recording has no video.')
    await expect(view.locator('#missing-older')).toBeHidden()

    await view.getByRole('button', { name: 'Swap the sides' }).click()
    await expect(rows(view).locator('.status')).toHaveText(['Same', 'Changed', 'Removed', 'Changed', 'Changed'])
    await expect(view.locator('#compare-notice')).toContainText('The sides are swapped')
    expect(hash(view)).toMatch(/^#2SP\/TC-12\/compare\/20261208-2b20650\/20261224-3e91e25/)
  })

  test('a change that is nearly that of an earlier step can be read in its own', async ({ page: view, testinySite }) => {
    const text = (...last) => Object.fromEntries(last.map((word, index) => [index + 1, page(`  - text: one two three four five six seven eight nine${word}`)]))
    const [left, right] = [older, { ...older, run: newer.run }]
    const url = await testinySite({ cases, sets: [setOf(left, text('', ''), { date: '2026-12-08', commit: '2b20650' }), setOf(right, text(' and ten off', ' and ten on'), { date: '2026-12-24', commit: '3e91e25' })] })
    await view.goto(`${url}${Link}/step-2`)
    await expect(details(view).locator('.line.added')).toBeHidden()
    await details(view).getByText('1 change nearly as in step 1').click()
    await expect(details(view).locator('.line.added')).toHaveText(/nine and ten on\s*$/)

    await details(view).getByRole('button', { name: 'Go to step 1' }).press('Enter')
    await expect(current(view)).toHaveText('Open the machines')
    await expect(details(view).getByRole('heading', { level: 2 })).toBeFocused()
    await expect(details(view)).toContainText('nearly so in step 2')
  })

  test('another page, a notification and lines that were left out are told', async ({ page: view, testinySite }) => {
    const toast = text => page('  - region "Notifications (F8)":', '    - list:', `      - listitem: ${text}`)
    const [left, right] = [older, { ...older, run: newer.run }]
    const output = outputOf(right, { 1: { url: '/acme/overview', lines: page('  - text: Another') }, 2: toast('Saved'), 3: page() })
    output.steps[3].observations.page.truncated = 7
    const url = await testinySite({ cases, sets: [
      setOf(left, { 1: page(), 2: toast('Created'), 3: page() }, { date: '2026-12-08', commit: '2b20650' }),
      filesOf({ date: '2026-12-24', commit: '3e91e25', timeline: right, input: inputOf(right), output }),
    ] })
    await view.goto(`${url}${Link}/step-1`)
    await expect(details(view)).toContainText('The step ends on another page: /<organization>/<project>/machines became /acme/overview. What the two pages show is not compared.')
    await view.keyboard.press('n')
    await expect(details(view).locator('.block.muted')).toContainText('a notification, which does not count')
    await view.keyboard.press('n')
    await expect(details(view)).toContainText('The recordings left out lines of page: a difference in them is not seen here.')
    await expect(rows(view).locator('.status')).toHaveText(['Same', 'Changed', 'Same', 'Same'])
  })

  test('what the tests were given is told as far as it is known', async ({ page: view, testinySite }) => {
    const model = { name: 'large', resource: 'MachineTests.json', hash: 'sha256:3333', value: { rows: 40 } }
    const varied = inputOf(newer, { variant: 'large', model, placeholders: { '<new>': 'press-9' } })
    const given = view.locator('#compare-given')
    const cells = label => given.getByRole('row', { name: label, includeHidden: true }).first().locator('td')
    const open = async (left, right) => {
      const url = await testinySite({ cases, sets: [olderSet(left), newerSet(right)] })
      await view.goto(`${url}${Link}`)
    }

    await open({ input: null }, {})
    await expect(given).toHaveText('Nothing differs in what is known of what the tests were given. The code of the test changed.')
    await open({}, { input: varied })
    await expect(cells('Variant')).toHaveText(['none', 'large'])
    await expect(cells('Declared model')).toHaveText(['none', 'large'])
    await expect(cells('Placeholders')).toHaveText(['none', '<new>'])
    await open({ input: null }, { input: varied })
    await expect(cells('Variant')).toHaveText(['not known', 'large'])
  })

  test('a step whose picture differs is called so on the time line too', async ({ page: view, testinySite, video }) => {
    const [left, right] = [older, newer].map(({ run }) => timelineOf({ steps: [{ ...Open, ms: 2000 }, { ...Kind, ms: 2000 }], startedAt: run.startedAt, commit: run.commit }))
    const boxes = [{ x: 0, y: 0, w: 0.15, h: 0.94, color: '#d9d9f3' }, { x: 0.2, y: 0.1, w: 0.7, h: 0.1, color: '#445566' }]
    const other = { x: 0.4, y: 0.4, w: 0.2, h: 0.2, color: '#112233' }
    const url = await testinySite({ cases, sets: [
      setOf(left, {}, { date: '2026-12-08', commit: '2b20650', video: await video(left, [{ fromMs: 0, boxes }]) }),
      setOf(right, {}, { date: '2026-12-24', commit: '3e91e25', video: await video(right, [{ fromMs: 0, boxes }, { fromMs: 3300, boxes: [...boxes, other] }]) }),
    ] })
    await view.goto(`${url}${Link}/step-2`)
    const segment = view.locator('#compare-segments [data-row="2"]')
    await expect(segment).toHaveAttribute('aria-label', 'Step 2 · Choose the kind: Picture differs, at 0:03')
    await expect(segment).toHaveAttribute('title', 'Step 2 · Choose the kind: Picture differs')
    await expect(segment).toHaveClass(/picture/)
    await expect(view.locator('#compare-status')).toHaveText('Step 2 · Choose the kind: Picture differs')

    await view.getByLabel('It differs above').fill('50')
    await view.getByLabel('It differs above').press('Enter')
    await expect(segment).toHaveAttribute('aria-label', 'Step 2 · Choose the kind: Same, at 0:03')
    await expect(segment).not.toHaveClass(/picture/)
    await expect(view.locator('#compare-status')).toHaveText('Step 2 · Choose the kind: Same')
  })

  test('changes only leaves out what is the same, also at the next visit', async ({ page: view, testinySite }) => {
    const url = await testinySite({ cases, sets: [olderSet(), newerSet()] })
    await view.goto(`${url}${Link}`)
    await expect(rows(view).filter({ visible: true })).toHaveCount(5)
    await view.getByLabel('Changes only').check()
    await expect(rows(view).filter({ visible: true })).toHaveCount(4)
    await view.getByLabel('Layout').selectOption('stacked')

    await view.reload()
    await expect(rows(view).filter({ visible: true })).toHaveCount(4)
    await expect(view.locator('#compare-pair')).toHaveClass(/stacked/)
  })
})

test.describe('the way through it', () => {
  test('the keys go from step to step and from change to change, and the address follows', async ({ page: view, testinySite }) => {
    const url = await testinySite({ cases, sets: [olderSet(), newerSet()] })
    await view.goto(`${url}${Link}`)
    await expect(current(view), 'the first change').toHaveText('Open the machines')
    await view.keyboard.press('p')
    await expect(current(view)).toHaveText('Preparation')
    expect(hash(view)).toBe(`${Link}/preparation`)
    await view.keyboard.press('j')
    await view.keyboard.press('j')
    await expect(current(view)).toHaveText('Choose the kind')

    // A control that was clicked keeps its Space, and no other key.
    await view.getByLabel('Changes only').click()
    await view.keyboard.press('n')
    await expect(current(view)).toHaveText('Create a machine')
    await view.keyboard.press('k')
    await expect(current(view)).toHaveText('Choose the kind')
    expect(hash(view)).toBe(`${Link}/step-2`)
    for (let press = 0; press < 5; press++) {
      await view.keyboard.press('n')
    }

    await expect(current(view)).toHaveText('Delete the machine')
    await expect(view.locator('#compare-status')).toHaveText('Step 3 → 4 · Delete the machine: Changed')
  })

  test('both videos play under one clock, and one waits in a step that it does not have', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await withVideos(video) })
    await view.goto(`${url}${Link}/step-1`)
    const [left, right] = [view.locator('#video-older'), view.locator('#video-newer')]
    await expect.poll(() => timeOf(left)).toBeCloseTo(1000, -1)
    await expect.poll(() => timeOf(right)).toBeCloseTo(1000, -1)

    await view.keyboard.press(' ')
    await expect(view.locator('#compare-play')).toHaveText('Pause')
    await expect(current(view)).toHaveText('Choose the kind')
    await expect(view.locator('#missing-older')).toBeVisible()
    await expect.poll(() => left.evaluate(node => node.paused)).toBe(true)
    await view.keyboard.press(' ')
    await expect(view.locator('#compare-play')).toHaveText('Play')
    expect(await right.evaluate(node => node.paused)).toBe(true)
    expect(await timeOf(left)).toBeCloseTo(2000, -2)

    // One picture on, both stand still.
    const before = await timeOf(right)
    await view.keyboard.press('.')
    await expect.poll(() => timeOf(right)).toBeCloseTo(before + 40, -1)
    await view.keyboard.press(',')
    await expect.poll(() => timeOf(right)).toBeCloseTo(before, -1)
  })

  test('a video goes back at once to a short step that moved', async ({ page: view, testinySite, video }) => {
    const [first, second] = ['First', 'Second'].map(name => ({ title: `Choose the ${name}`, ms: 300, events: [click(`radio "${name}"`)] }))
    const last = { title: 'Save', ms: 1500, events: [click('button "Save"')] }
    const [left, right] = [timelineOf({ steps: [first, second, last], startedAt: '2026-12-08T10:00:00Z' }), timelineOf({ steps: [second, first, last] })]
    const url = await testinySite({ cases, sets: [
      setOf(left, {}, { date: '2026-12-08', commit: '2b20650', video: await video(left, colors(left)) }),
      setOf(right, {}, { date: '2026-12-24', commit: '3e91e25', video: await video(right, colors(right)) }),
    ] })
    await view.goto(`${url}${Link}/step-1`)
    await expect(rows(view).locator('.status')).toHaveText(['Same', 'Same', 'Moved', 'Same'])
    await expect.poll(() => timeOf(view.locator('#video-older'))).toBeCloseTo(1300, -1)

    const played = await view.evaluate(() => new Promise(done => {
      const times = []
      const watch = () => {
        times.push(Math.round(document.getElementById('video-older').currentTime * 1000))
        times.at(-1) > 1700 ? done(times) : requestAnimationFrame(watch)
      }
      document.getElementById('compare-play').click()
      requestAnimationFrame(watch)
    }))
    expect(played.filter(ms => ms > 1000 && ms < 1290).length, JSON.stringify(played)).toBeGreaterThan(3)
  })

  test('both videos play together when it is not known where the steps of one are', async ({ page: view, testinySite, video }) => {
    const times = () => view.evaluate(() => ['older', 'newer'].map(side => document.getElementById(`video-${side}`).currentTime * 1000))
    for (const files of [{ left: { timeline: null } }, { right: { timeline: null } }, { right: { timeline: { ...newer, steps: [] } } }]) {
      const url = await testinySite({ cases, sets: await withVideos(video, files) })
      await view.goto(`${url}${Link}/preparation`)
      await expect(view.locator('#compare-position'), 'as long as the longer one').toHaveAttribute('max', '5500')
      await view.locator('#compare-play').click()
      await expect.poll(async () => Math.min(...await times())).toBeGreaterThan(400)
      const [left, right] = await times()
      expect(Math.abs(left - right), JSON.stringify([left, right])).toBeLessThan(250)
    }
  })

  test('the page stays at its step when the length of a video becomes known', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await withVideos(video, { right: { timeline: null } }) })
    for (const [step, name, ms] of [['/step-2', 'Choose the kind', 2000], ['', 'Open the machines', 1000]]) {
      await view.goto('about:blank')
      await view.goto(`${url}${Link}${step}`)
      await expect(view.locator('#compare-position')).toHaveAttribute('max', '5500')
      await expect.poll(() => timeOf(view.locator('#video-older'))).toBeCloseTo(ms, -1)
      await expect.poll(() => timeOf(view.locator('#video-newer'))).toBeCloseTo(ms, -1)
      await expect(current(view)).toHaveText(name)
    }
  })

  test('a step that starts between two milliseconds shows its own caption, together and apart', async ({ page: view, testinySite, video }) => {
    // Each step starts a little before the full millisecond at which its caption does, and the one before it ends.
    const sets = await Promise.all([[older, '2026-12-08', '2b20650', 999.6], [newer, '2026-12-24', '3e91e25', 1475.694]].map(async ([{ run }, date, commit, ms]) => {
      const timeline = timelineOf({ preparation: { ms, events: [] }, steps: [Open], startedAt: run.startedAt, commit: run.commit })
      const set = setOf(timeline, {}, { date, commit, video: await video(timeline, colors(timeline)) })
      const start = `00:0${(Math.round(ms) / 1000).toFixed(3)}`
      set.files[`${set.base}.vtt`] = Buffer.from(`WEBVTT\n\n00:00.000 --> ${start}\nPreparation\n\n${start} --> 00:03.000\nStep 1\n`)
      return set
    }))
    const captionsAre = async text => {
      for (const side of ['older', 'newer']) {
        await expect.poll(() => view.locator(`#video-${side}`).evaluate(node => [...[...node.textTracks].find(track => track.kind === 'captions')?.activeCues ?? []].map(cue => cue.text)), side).toEqual([text])
      }
    }
    const url = await testinySite({ cases, sets })
    await view.goto(`${url}${Link}/step-1`)
    await captionsAre('Step 1')

    await view.getByLabel('Play together').uncheck()
    await view.keyboard.press('p')
    await captionsAre('Preparation')
    await view.keyboard.press('n')
    await captionsAre('Step 1')
    await expect(current(view)).toHaveText('Open the machines')
  })

  test('a video that waits shows the caption of the step that it ended', async ({ page: view, testinySite, video }) => {
    const [left, right] = await withVideos(video)
    left.files[`${left.base}.vtt`] = Buffer.from('WEBVTT\n\n00:01.000 --> 00:02.000\nOpen the machines\n\n00:02.000 --> 00:03.500\nCreate a machine\n')
    const url = await testinySite({ cases, sets: [left, right] })
    const captions = () => view.locator('#video-older').evaluate(node => [...[...node.textTracks].find(track => track.kind === 'captions')?.activeCues ?? []].map(cue => cue.text))
    await view.goto(`${url}${Link}/step-2`)
    await expect(view.locator('#missing-older')).toBeVisible()
    await expect.poll(captions).toEqual(['Open the machines'])
    await view.keyboard.press('n')
    await expect.poll(captions).toEqual(['Create a machine'])
    await view.getByLabel('Play together').uncheck()
    await view.keyboard.press('p')
    await expect.poll(captions).toEqual(['Open the machines'])
  })

  test('the playing ends with the longer recording and starts again', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await withVideos(video) })
    await view.goto(`${url}${Link}/step-4`)
    await expect.poll(() => timeOf(view.locator('#video-newer'))).toBeCloseTo(4500, -1)
    await view.getByLabel('Speed').last().selectOption('2')
    await view.getByRole('button', { name: 'Play', exact: true }).click()
    await expect(view.getByRole('button', { name: 'Pause' })).toBeVisible()
    await expect(view.getByRole('button', { name: 'Play', exact: true })).toBeVisible()
    await expect(view.locator('#compare-time')).toHaveText('Older 0:04 · Newer 0:05')
    await view.getByRole('button', { name: 'Play', exact: true }).click()
    await expect(current(view)).toHaveText('Preparation')
  })

  test('each video plays on its own, and the steps follow the one that was used', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await withVideos(video) })
    await view.goto(`${url}${Link}`)
    await expect.poll(() => timeOf(view.locator('#video-older'))).toBeCloseTo(1000, -1)
    await view.getByLabel('Play together').uncheck()
    await expect(view.locator('#video-older')).toHaveAttribute('controls', '')

    await rows(view).nth(2).click()
    await expect(current(view), 'a step that the used video does not have').toHaveText('Choose the kind')
    await view.locator('#video-older').evaluate(node => node.play())
    await expect(current(view)).toHaveText('Create a machine')
    expect(await view.locator('#video-newer').evaluate(node => node.paused)).toBe(true)
  })

  test('the keys pass over a step that the video playing on its own does not have', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await withVideos(video) })
    await view.goto(`${url}${Link}/step-3`)
    const left = view.locator('#video-older')
    await expect.poll(() => timeOf(left)).toBeCloseTo(2000, -1)
    await view.getByLabel('Speed').last().selectOption('0.25')
    await view.getByLabel('Play together').uncheck()
    await left.evaluate(node => node.play())
    await expect.poll(() => timeOf(left)).toBeGreaterThan(2020)

    const goes = async (key, name, step) => {
      await view.keyboard.press(key)
      await expect(current(view), key).toHaveText(name)
      expect(hash(view)).toBe(`${Link}/${step}`)
    }
    await goes('p', 'Open the machines', 'step-1')
    await goes('p', 'Preparation', 'preparation')
    await goes('n', 'Open the machines', 'step-1')
    await goes('n', 'Create a machine', 'step-3')
    await goes('k', 'Open the machines', 'step-1')
    await goes('j', 'Create a machine', 'step-3')
    expect(await left.evaluate(node => node.paused), 'it plays all the time').toBe(false)

    await left.evaluate(node => node.pause())
    await goes('p', 'Choose the kind', 'step-2')
  })

  test('the keys reach a last step that the video playing on its own does not have', async ({ page: view, testinySite, video }) => {
    const longer = timelineOf({ steps: [Open, create('press-1', 'It is in the list.'), remove('No machines'), { ...Kind, title: 'Read the audit' }] })
    const url = await testinySite({ cases, sets: [olderSet({ video: await video(older, colors(older)) }), setOf(longer, {}, { date: '2026-12-24', commit: '3e91e25', video: await video(longer, colors(longer)) })] })
    const left = view.locator('#video-older')
    await view.goto(`${url}${Link}/step-3`)
    await expect.poll(() => timeOf(left)).toBeGreaterThan(3000)
    await view.getByLabel('Speed').last().selectOption('0.25')
    await view.getByLabel('Play together').uncheck()
    for (const key of ['n', 'j']) {
      await rows(view).nth(3).click()
      await left.evaluate(node => node.play())
      await expect(current(view)).toHaveText('Delete the machine')
      await view.keyboard.press(key)
      await expect(current(view), key).toHaveText('Read the audit')
      await expect.poll(() => left.evaluate(node => node.paused), 'it is at its end').toBe(true)
      expect(hash(view)).toBe(`${Link}/step-4`)
    }
  })

  test('a video on its own stays where the viewer moved it, and the page follows it', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await withVideos(video) })
    await view.goto(`${url}${Link}`)
    const [left, right] = [view.locator('#video-older'), view.locator('#video-newer')]
    const move = (side, seconds) => side.evaluate((node, to) => {
      node.currentTime = to
    }, seconds)
    const areAt = async (olderMs, newerMs) => {
      await expect.poll(() => timeOf(left)).toBeCloseTo(olderMs, -1)
      await expect.poll(() => timeOf(right)).toBeCloseTo(newerMs, -1)
    }
    await areAt(1000, 1000)
    await view.getByLabel('Play together').uncheck()
    await move(right, 2.5)
    await expect(current(view)).toHaveText('Choose the kind')
    await expect(view.locator('#missing-older'), 'it shows a step of its own').toBeHidden()
    await expect(view.locator('#compare-time')).toHaveText('Older 0:01 · Newer 0:02')
    await move(left, 4)
    await expect(current(view)).toHaveText('Delete the machine')
    await expect(view.locator('#compare-time')).toHaveText('Older 0:04 · Newer 0:02')

    await view.getByLabel('Captions').last().uncheck()
    await view.getByLabel('Changes only').check()
    await view.getByLabel('Layout').selectOption('stacked')
    await view.getByLabel('Mark what differs in the picture').uncheck()
    await areAt(4000, 2500)
    await view.getByLabel('Changes only').press('.')
    await areAt(4040, 2500)

    await view.getByLabel('Play together').check()
    await areAt(4040, 5040)
    await expect(view.locator('#compare-time')).toHaveText('Older 0:04 · Newer 0:05')
  })

  test('the page follows a video that the viewer moves while the other one plays on', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await withVideos(video) })
    await view.goto(`${url}${Link}`)
    const [left, right] = [view.locator('#video-older'), view.locator('#video-newer')]
    await expect.poll(() => timeOf(right)).toBeCloseTo(1000, -1)
    await view.getByLabel('Play together').uncheck()
    await view.locator('#compare-speed').selectOption('0.25')
    await view.locator('#compare-play').click()
    await expect.poll(() => timeOf(right)).toBeGreaterThan(1050)
    await expect(current(view)).toHaveText('Open the machines')

    await left.evaluate(node => {
      node.currentTime = 4
    })
    await expect(current(view)).toHaveText('Delete the machine')
    const before = await timeOf(right)
    await expect.poll(() => timeOf(right), 'it plays on').toBeGreaterThan(before + 50)
    await expect(current(view), 'which does not take the steps back').toHaveText('Delete the machine')
    expect(await timeOf(left)).toBeCloseTo(4000, -1)
  })

  test('the captions and the speed are those that the viewer chose', async ({ page: view, testinySite, video }) => {
    const url = await testinySite({ cases, sets: await withVideos(video) })
    await view.goto(`${url}${Link}/preparation`)
    const videos = ['older', 'newer'].map(side => view.locator(`#video-${side}`))
    const each = async (read, value) => {
      for (const locator of videos) {
        await expect.poll(() => locator.evaluate(read)).toBe(value)
      }
    }
    const captions = node => [...node.textTracks].find(track => track.kind === 'captions')?.mode
    await each(captions, 'showing')
    await view.getByLabel('Captions').last().uncheck()
    await each(captions, 'hidden')

    await view.getByLabel('Speed').last().selectOption('2')
    await view.keyboard.press('Tab')
    await view.locator('#compare-play').click()
    await expect(current(view)).toHaveText('Open the machines')
    await each(node => Math.round(node.playbackRate), 2)
    const pace = await videos[1].evaluate(async node => {
      const [time, now] = [node.currentTime, performance.now()]
      await new Promise(done => setTimeout(done, 600))
      return (1000 * (node.currentTime - time)) / (performance.now() - now)
    })
    expect(pace, 'the clock is as fast as the videos').toBeGreaterThan(1.5)
  })

  test('a side that would play too slowly is moved picture by picture', async ({ page: view, testinySite, video }) => {
    const [left, right] = [[older, 600], [newer, 2000]].map(([{ run }, ms]) => timelineOf({ steps: [{ ...Open, ms }], startedAt: run.startedAt, commit: run.commit }))
    const url = await testinySite({ cases, sets: [
      setOf(left, {}, { date: '2026-12-08', commit: '2b20650', video: await video(left, colors(left)) }),
      setOf(right, {}, { date: '2026-12-24', commit: '3e91e25', video: await video(right, colors(right)) }),
    ] })
    await view.goto(`${url}${Link}/step-1`)
    const [slow, fast] = [view.locator('#video-older'), view.locator('#video-newer')]
    await expect.poll(() => timeOf(slow)).toBeCloseTo(1000, -1)
    await expect.poll(() => timeOf(fast)).toBeCloseTo(1000, -1)
    await view.getByLabel('Speed').last().selectOption('0.25')
    await view.locator('#compare-play').click()
    await expect.poll(() => timeOf(fast)).toBeGreaterThan(1250)
    expect(await fast.evaluate(node => node.paused)).toBe(false)
    expect(await slow.evaluate(node => node.paused)).toBe(true)
    expect(await timeOf(slow)).toBeGreaterThan(1030)
  })

  test('the slider and a segment of the time line move both', async ({ page: view, testinySite }) => {
    const url = await testinySite({ cases, sets: [olderSet(), newerSet()] })
    await view.goto(`${url}${Link}`)
    await view.locator('#compare-segments').getByRole('button', { name: /^Step 3 → 4 · Delete the machine: Changed/ }).click()
    await expect(current(view)).toHaveText('Delete the machine')
    const slider = view.getByRole('slider', { name: 'Position in both recordings' })
    await slider.focus()
    await view.keyboard.press('Home')
    await expect(current(view)).toHaveText('Preparation')
    await expect(slider).toHaveAttribute('aria-valuetext', 'Older 0:00 · Newer 0:00')
    expect(hash(view)).toBe(`${Link}/preparation`)

    await view.keyboard.press(' ')
    await expect(view.locator('#compare-play'), 'a slider has no use for Space').toHaveText('Pause')
  })
})

test.describe('the ways to it', () => {
  test('from the list of the helper, to one recording alone and back', async ({ page: view, testinySite }) => {
    const url = await testinySite({ cases, sets: [olderSet(), newerSet()] })
    await view.goto(url)
    await view.getByRole('button', { name: 'Find' }).click()
    await view.locator('#source-cases button').click()
    await expect(view.getByRole('button', { name: /^Compare .* with an older recording/ }), 'the oldest has nothing older').toHaveCount(1)
    await view.getByRole('button', { name: 'Compare 2026-12-24 · 3e91e25 with an older recording' }).click()
    await expect(view.locator('#compare-title')).toHaveText('Machines are listed')
    expect(hash(view)).toBe(`${Link}/step-1`)

    await view.keyboard.press('j')
    await view.keyboard.press('j')
    await view.getByRole('button', { name: 'Open the older recording alone' }).click()
    await expect(view.locator('#player')).toBeVisible()
    await expect(view.locator('#compare')).toBeHidden()
    await expect(view.locator('#steps .step.current .name')).toHaveText('Create a machine')
    expect(hash(view)).toBe('#2SP/TC-12/20261208-2b20650/step-2')

    await view.goBack()
    await expect(view.locator('#compare')).toBeVisible()
    await expect(current(view)).toHaveText('Create a machine')
  })

  test('a step that a recording by itself does not have is no step of a link', async ({ page: view, testinySite }) => {
    const url = await testinySite({ cases, sets: [olderSet({ timeline: null }), newerSet()] })
    await view.goto(`${url}${Link}/step-3`)
    await view.getByRole('button', { name: 'Open the older recording alone' }).click()
    await expect(view.locator('#notice')).toContainText('No timeline or chapters')
    await expect(view.locator('#notice')).not.toContainText('The link names')
    expect(hash(view)).toBe('#2SP/TC-12/20261208-2b20650')
  })

  test('from the player, with another pair chosen', async ({ page: view, testinySite }) => {
    const oldest = setOf(timelineOf({ steps: [Open], startedAt: '2026-12-01T10:00:00Z', commit: 'a'.repeat(40) }), {}, { date: '2026-12-01', commit: 'aaaaaaa' })
    const url = await testinySite({ cases, sets: [oldest, olderSet(), newerSet()] })
    await view.goto(`${url}#2SP/TC-12`)
    await view.getByRole('button', { name: 'Compare with an older recording' }).click()
    await expect(view.locator('#choose-older')).toHaveValue('20261208-2b20650')

    await view.locator('#choose-older').selectOption('20261201-aaaaaaa')
    await expect(rows(view).locator('.status')).toHaveText(['Same', 'Changed', 'New', 'New', 'New'])
    await expect(view.locator('#compare-guess')).toBeHidden()

    await view.locator('#choose-newer').selectOption('20261201-aaaaaaa')
    await expect(view.locator('#compare-told')).toContainText('one recording twice')
    await expect(view.locator('#choose-newer')).toHaveValue('20261224-3e91e25')
    await expect(rows(view)).toHaveCount(5)
  })

  test('a pair that is refused or cannot be read leaves the one before, and its loading, as it is', async ({ page: view, store, storeSite, video }) => {
    const [left, right] = await withVideos(video)
    for (const set of [damaged(setOf(older, {}, { date: '2026-12-01', commit: 'aaaaaaa' })), left, right]) {
      await store.add('12', set)
    }

    let release = null
    const held = new Promise(resolve => {
      release = resolve
    })
    await view.route(/raw.*2b20650\.webm/, async route => {
      await held
      await route.continue().catch(() => {})
    })
    await view.goto(`${storeSite}#~/12/compare/20261224-3e91e25/20261208-2b20650`)
    await expect(view.locator('#told-older')).toHaveText('Loading the video…')
    await view.locator('#choose-newer').selectOption('20261208-2b20650')
    await expect(view.locator('#compare-told')).toContainText('one recording twice')
    await expect(view.locator('#choose-newer')).toHaveValue('20261224-3e91e25')
    await view.locator('#choose-older').selectOption('20261201-aaaaaaa')
    await expect(view.locator('#compare-told')).toContainText('The recordings could not be compared')
    await expect(view.locator('#choose-older')).toHaveValue('20261208-2b20650')

    release()
    await expect(view.locator('#told-older')).toBeHidden()
    await expect.poll(() => view.locator('#video-older').evaluate(node => node.readyState)).toBeGreaterThan(0)
    await expect(view.locator('#compare-pictures')).toContainText('The picture differs at the end of')
  })

  test('the focus of a button that goes with its view is on the heading of the next one', async ({ page: view, testinySite }) => {
    const url = await testinySite({ cases, sets: [olderSet(), newerSet()] })
    await view.goto(`${url}#2SP/TC-12`)
    await view.getByRole('button', { name: 'Compare with an older recording' }).press('Enter')
    await expect(view.locator('#compare-title')).toBeFocused()
    await view.getByRole('button', { name: 'Open the newer recording alone' }).press('Enter')
    await expect(view.locator('#title')).toBeFocused()
    await view.locator('#to-source').press('Enter')
    await expect(view.locator('#empty-title')).toBeFocused()
  })

  test('what was said about one choice does not stay for the next', async ({ page: view, testinySite, publicPage }) => {
    const url = await testinySite({ cases, sets: [olderSet(), newerSet()] })
    await view.goto(`${url}#2SP/TC-12/20261208-2b20650`)
    await view.getByRole('button', { name: 'Compare with an older recording' }).click()
    await expect(view.locator('#player-status')).toContainText('nothing older to compare')
    await view.locator('#to-source').click()
    await expect(view.locator('#source-status'), 'the list says again what it holds').toHaveText('TC-12 · Machines are listed: 2 recording(s), the newest first.')
    await view.locator('#source-sets button.set').first().click()
    await expect(view.locator('#player')).toBeVisible()
    await expect(view.locator('#player-status')).toHaveText('')

    await view.goto(publicPage)
    await drop(view, uploadOf(olderSet(), newerSet()))
    await view.locator('#pick-older').selectOption('case-12-20261224-3e91e25')
    await view.getByRole('button', { name: 'Compare', exact: true }).click()
    await expect(view.locator('#pick-problem')).toContainText('one recording twice')
    await drop(view, uploadOf(olderSet(), newerSet()))
    await expect(view.locator('#pick-older')).toHaveValue('case-12-20261208-2b20650')
    await expect(view.locator('#pick-problem')).toHaveText('')
  })

  test('of dropped sets of one day, by the times at which their tests started', async ({ page: view, publicPage }) => {
    const [morning, evening] = [['fffffff', '08'], ['aaaaaaa', '20']].map(([commit, hour]) => filesOf({ commit, timeline: timelineOf({ steps: [Open], commit, startedAt: `2026-12-24T${hour}:00:00Z` }) }))
    await view.goto(publicPage)
    await drop(view, uploadOf(morning, evening))
    await expect(view.locator('#pick-newer')).toHaveValue(evening.base)
    await expect(view.locator('#pick-older')).toHaveValue(morning.base)
  })

  test('of the dropped folders of some runs, whose names tell no case, by their timelines', async ({ page: view, publicPage }) => {
    const runs = [['c-first', '01'], ['b-second', '02'], ['a-third', '03']].map(([folder, day]) => {
      const { files } = filesOf({ commit: 'fffffff', timeline: timelineOf({ steps: [Open], commit: day.at(-1).repeat(40), startedAt: `2026-12-${day}T08:00:00Z` }) })
      return { folder, files: Object.entries(files).map(([name, buffer]) => ({ name: name.endsWith('.timeline.json') ? 'timeline.json' : name.endsWith('.chapters.vtt') ? 'chapters.vtt' : 'recording.vtt', buffer })) }
    })
    await view.goto(publicPage)
    await dropFolders(view, runs)
    await expect(view.locator('#pick-newer')).toHaveValue('a-third/recording')
    await expect(view.locator('#pick-older')).toHaveValue('b-second/recording')
  })

  test('from dropped files, which have no link', async ({ page: view, publicPage }) => {
    const other = timelineOf({ steps: [Open], caseId: '13', caseTitle: 'Another case', method: 'Another_Test' })
    await view.goto(publicPage)
    await drop(view, uploadOf(olderSet(), newerSet(), filesOf({ caseId: '13', commit: '3e91e25', timeline: other })))
    await expect(view.locator('#pick-newer')).toHaveValue('case-12-20261224-3e91e25')
    await expect(view.locator('#pick-older')).toHaveValue('case-12-20261208-2b20650')
    await view.getByRole('button', { name: 'Compare', exact: true }).click()
    await expect(rows(view)).toHaveCount(5)
    await expect(view.locator('#compare-copy')).toBeHidden()
    expect(hash(view)).toBe('')
    await view.keyboard.press('n')
    expect(hash(view)).toBe('')

    await view.locator('#choose-older').selectOption('case-13-20261224-3e91e25')
    await expect(view.locator('#compare-notice')).toContainText('two different cases')
  })

  test('the link of a comparison is copied with its step', async ({ page: view, context, testinySite }) => {
    await context.grantPermissions(['clipboard-read', 'clipboard-write'])
    const url = await testinySite({ cases, sets: [olderSet(), newerSet()] })
    await view.goto(`${url}#2SP/TC-12/compare`)
    await view.locator('#compare-copy').click()
    await expect(view.locator('#compare-copied')).toHaveText('Copied.')
    expect(await view.evaluate(() => navigator.clipboard.readText())).toBe(`${url}${Link}/step-1`)
  })
})

test.describe('what cannot be compared', () => {
  test('a case with one recording shows it alone', async ({ page: view, testinySite }) => {
    const url = await testinySite({ cases, sets: [newerSet()] })
    await view.goto(`${url}#2SP/TC-12/compare`)
    await expect(view.locator('#player')).toBeVisible()
    await expect(view.locator('#notice')).toContainText('nothing older to compare')
    await expect(view.locator('#compare-older')).toBeHidden()
  })

  test('a case with one recording shows it at the step of the link', async ({ page: view, testinySite }) => {
    const url = await testinySite({ cases, sets: [newerSet()] })
    await view.goto(`${url}#2SP/TC-12/compare/step-3`)
    await expect(view.locator('#notice')).toContainText('nothing older to compare')
    await expect(view.locator('#steps .step.current .name')).toHaveText('Create a machine')
    expect(hash(view)).toBe('#2SP/TC-12/20261224-3e91e25/step-3')

    await view.goto(`${url}#2SP/TC-12/compare/older-step-3`)
    await expect(view.locator('#notice')).toContainText('The link names older-step-3, which this recording does not have.')
  })

  test('nothing older for a set of the list shows it alone, and Back goes to the list', async ({ page: view, store, storeSite }) => {
    await store.add('12', olderSet({ timeline: null, video: Buffer.from('no timeline') }))
    await store.add('12', newerSet())
    await view.goto(storeSite)
    await view.getByRole('button', { name: 'Find' }).click()
    await view.locator('#source-cases button').click()
    await view.getByRole('button', { name: /^Compare .* with an older recording/ }).click()
    await expect(view.locator('#notice')).toContainText('nothing older to compare')
    await view.goBack()
    await expect(view.locator('#source-sets')).toBeVisible()
    expect(hash(view)).toBe('')
  })

  test('a link to one recording twice, or to one that is gone, says so', async ({ page: view, testinySite }) => {
    const url = await testinySite({ cases, sets: [olderSet(), newerSet()] })
    await view.goto(`${url}#2SP/TC-12/compare/20261224-3e91e25/20261224-3e91e25`)
    await expect(view.locator('#linked')).toContainText('one recording twice')
    await view.goto('about:blank')
    await view.goto(`${url}#2SP/TC-12/compare/20261224-3e91e25/20261001-abcdef1`)
    await expect(view.locator('#linked')).toContainText('There is no recording 20261001-abcdef1')
    await expect(view.locator('#source-sets button.set')).toHaveCount(2)
  })

  test('a recording without a timeline or a video is still compared by its models', async ({ page: view, testinySite, video }) => {
    const [, right] = await withVideos(video)
    const url = await testinySite({ cases, sets: [olderSet({ timeline: null }), right] })
    await view.goto(`${url}${Link}`)
    await expect(view.locator('#compare-notice')).toContainText('The older recording does not have a timeline')
    await expect(view.locator('#told-older')).toHaveText('This recording has no video.')
    await expect(rows(view).locator('.status')).toHaveText(['Same', 'Changed', 'Changed', 'Changed', 'New'])
    await view.keyboard.press('n')
    await expect.poll(() => timeOf(view.locator('#video-newer'))).toBeCloseTo(2000, -1)
  })

  test('a video that cannot be loaded is told in its place', async ({ page: view, store, storeSite, video }) => {
    for (const set of await withVideos(video)) {
      await store.add('12', set)
    }

    await view.route(/raw.*2b20650\.webm/, route => route.fulfill({ status: 502, body: '{}' }))
    await view.goto(`${storeSite}#~/12/compare`)
    await expect(view.locator('#told-older')).toContainText('case-12-20261208-2b20650.webm could not be downloaded (502)')
    await expect.poll(() => view.locator('#video-newer').evaluate(node => node.readyState)).toBeGreaterThan(0)
    await view.keyboard.press('n')
    await expect(current(view)).toHaveText('Choose the kind')
  })

  test('a failed recording did not reach the later steps', async ({ page: view, testinySite }) => {
    const failed = timelineOf({ steps: [Open, { ...create('press-2', 'It is in the list.'), outcome: 'Failed' }], outcome: 'Failed' })
    const url = await testinySite({ cases, sets: [olderSet(), setOf(failed, olderPages, { date: '2026-12-24', commit: '3e91e25' })] })
    await view.goto(`${url}${Link}/older-step-3`)
    await expect(rows(view).locator('.status')).toHaveText(['Same', 'Same', 'Changed', 'Not reached'])
    await expect(details(view)).toContainText('The newer recording failed before this step.')
  })

  test('a later choice wins over one that is still loading', async ({ page: view, store, storeSite }) => {
    await store.add('12', olderSet())
    await store.add('12', newerSet())
    let release = null
    const held = new Promise(resolve => {
      release = resolve
    })
    await view.route(/raw.*2b20650\.output\.json/, async route => {
      await held
      await route.continue().catch(() => {})
    })
    await view.goto(storeSite)
    await view.getByRole('button', { name: 'Find' }).click()
    await view.locator('#source-cases button').click()
    await view.getByRole('button', { name: /^Compare .* with an older recording/ }).click()
    await expect(view.locator('#source-status')).toHaveText('Reading the recordings…')
    await view.locator('#source-sets button.set').first().click()
    await expect(view.locator('#player')).toBeVisible()
    release()
    await view.waitForTimeout(300)
    await expect(view.locator('#compare')).toBeHidden()
    await expect(view.locator('#player-status')).toHaveText('')
    expect(hash(view)).toBe('#~/12/20261224-3e91e25/preparation')
  })
})
