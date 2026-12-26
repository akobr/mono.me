// The comparison of two recordings: from a link, from the helper's list, from the player and from dropped files, how it
// is read and played, and what it says when something is missing.
import { click, fill, filesOf, hasText, inputOf, outputOf, timelineOf, visible } from './support/recordings.mjs'
import { drop, expect, test, timeOf, uploadOf } from './support/site.mjs'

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
const withVideos = async video => [olderSet({ video: await video(older, colors(older)) }), newerSet({ video: await video(newer, colors(newer)) })]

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
    await expect(view.locator('#missing-older')).toBeVisible()
    await expect(view.locator('#missing-newer')).toBeHidden()

    await view.getByRole('button', { name: 'Swap the sides' }).click()
    await expect(rows(view).locator('.status')).toHaveText(['Same', 'Changed', 'Removed', 'Changed', 'Changed'])
    await expect(view.locator('#compare-notice')).toContainText('The sides are swapped')
    expect(hash(view)).toMatch(/^#2SP\/TC-12\/compare\/20261208-2b20650\/20261224-3e91e25/)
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
    expect(hash(view)).toBe('#~/12/20261224-3e91e25/preparation')
  })
})
