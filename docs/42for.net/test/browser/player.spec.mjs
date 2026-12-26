// The page with files of a viewer's own: what works on the public page, which may connect nowhere.
import { click, fill, filesOf, hasText, inputOf, open, outputOf, timelineOf, visible } from './support/recordings.mjs'
import { drop, expect, test, timeOf, uploadOf } from './support/site.mjs'

const steps = [
  { title: 'Open the machines', expected: 'The list shows them.', events: [click('link "Machines"'), visible('heading "Machines"')] },
  { title: 'Create a machine', expected: 'It is in the list.', events: [fill('textbox "Name"', 'press-1'), click('button "Save"'), hasText('row 1', 'press-1')] },
  { title: 'Delete the machine', expected: 'It is gone.', events: [click('button "Delete"'), visible('text "No machines"')] },
]
const scenes = [{ fromMs: 0, color: '#ffffff' }, { fromMs: 1000, color: '#ccddff' }, { fromMs: 2000, color: '#ddffcc' }, { fromMs: 3000, color: '#ffddcc' }]

async function recording(video, options = {}) {
  const timeline = timelineOf({ steps, ...options.timeline })
  return filesOf({
    caseId: '12',
    commit: '3e91e25',
    timeline,
    input: inputOf(timeline),
    output: outputOf(timeline, {}),
    video: await video(timeline, scenes),
    ...options.files,
  })
}

const current = page => page.locator('#steps .step.current .name')

test('dropped files play with their steps', async ({ page, publicPage, video }) => {
  const set = await recording(video)
  await page.goto(publicPage)
  await drop(page, uploadOf(set))

  await expect(page.locator('#title')).toHaveText('Machines are listed')
  await expect(page.locator('#steps .step')).toHaveCount(4)
  await expect(page.locator('#steps .step').nth(1)).toContainText('The list shows them.')
  await expect(page.locator('#chips')).toContainText('Passed')
  await expect.poll(() => page.locator('#video').evaluate(node => node.videoWidth)).toBe(640)
})

test('chosen files play, and other files can be opened after them', async ({ page, publicPage, video }) => {
  const set = await recording(video)
  await page.goto(publicPage)
  await page.locator('#files').setInputFiles(uploadOf(set))
  await expect(page.locator('#title')).toHaveText('Machines are listed')

  const other = timelineOf({ steps: steps.slice(0, 1), caseTitle: 'Another case', caseId: '13' })
  await page.locator('#files').setInputFiles(uploadOf(filesOf({ caseId: '13', commit: '3e91e25', timeline: other })))
  await expect(page.locator('#title')).toHaveText('Another case')
  await expect(page.locator('#steps .step')).toHaveCount(2)
})

test('a step, an event and a segment of the strip seek the video', async ({ page, publicPage, video }) => {
  await page.goto(publicPage)
  await page.locator('#files').setInputFiles(uploadOf(await recording(video)))
  const player = page.locator('#video')
  await expect.poll(() => player.evaluate(node => node.readyState)).toBeGreaterThan(0)

  await page.getByRole('button', { name: /^Step 2: Create a machine/ }).click()
  await expect.poll(() => timeOf(player)).toBeCloseTo(2010, -1)
  await expect(current(page)).toHaveText('Create a machine')

  await page.locator('#strip').getByRole('button', { name: /^Step 3/ }).click()
  await expect.poll(() => timeOf(player)).toBeCloseTo(3010, -1)
  await expect(current(page)).toHaveText('Delete the machine')

  await page.locator('#steps').getByRole('button', { name: /heading "Machines" is visible/ }).click()
  await expect(current(page)).toHaveText('Open the machines')
})

test('the keys go through the steps and play the video', async ({ page, publicPage, video }) => {
  await page.goto(publicPage)
  await page.locator('#files').setInputFiles(uploadOf(await recording(video)))
  const player = page.locator('#video')
  await expect(current(page)).toHaveText('Preparation')

  await page.keyboard.press('n')
  await expect(current(page)).toHaveText('Open the machines')
  await page.keyboard.press('n')
  await page.keyboard.press('n')
  await expect(current(page)).toHaveText('Delete the machine')
  await page.keyboard.press('n')
  await expect(current(page)).toHaveText('Delete the machine')
  await page.keyboard.press('p')
  await expect(current(page)).toHaveText('Create a machine')

  await page.keyboard.press('Space')
  await expect.poll(() => player.evaluate(node => node.paused)).toBe(false)
  await page.keyboard.press('Space')
  await expect.poll(() => player.evaluate(node => node.paused)).toBe(true)
})

test('the arrow keys move between the tabs shown', async ({ page, publicPage, video }) => {
  await page.goto(publicPage)
  await page.locator('#files').setInputFiles(uploadOf(await recording(video)))
  const tab = name => page.getByRole('tab', { name })
  await expect(tab('Steps')).toHaveAttribute('aria-selected', 'true')
  await expect(tab('Review')).toBeHidden()

  await tab('Steps').focus()
  await page.keyboard.press('ArrowRight')
  await expect(tab('Model')).toBeFocused()
  await expect(tab('Model')).toHaveAttribute('aria-selected', 'true')
  await expect(page.locator('#model')).toBeVisible()
  await expect(page.locator('#steps')).toBeHidden()

  await page.keyboard.press('ArrowRight')
  await expect(tab('Steps')).toBeFocused()
  await expect(page.locator('#steps')).toBeVisible()
})

test('a set without a video shows its steps, and says so', async ({ page, publicPage }) => {
  await page.goto(publicPage)
  await page.locator('#files').setInputFiles(uploadOf(filesOf({ commit: '3e91e25', timeline: timelineOf({ steps }) })))

  await expect(page.locator('#notice')).toContainText('No video')
  await expect(page.locator('#video')).toBeHidden()
  await page.locator('#steps').getByRole('button', { name: /^Step 2/ }).click()
  await expect(current(page)).toHaveText('Create a machine')
})

test('a broken timeline names its file, and the chapters stand in for it', async ({ page, publicPage }) => {
  const set = filesOf({ commit: '3e91e25', timeline: timelineOf({ steps }) })
  set.files[`${set.base}.timeline.json`] = Buffer.from('{ "schema": ')
  await page.goto(publicPage)
  await page.locator('#files').setInputFiles(uploadOf(set))

  await expect(page.locator('#notice')).toContainText(`${set.base}.timeline.json`)
  await expect(page.locator('#steps .step')).toHaveCount(3)
})

test('the files of several recordings are offered to choose from', async ({ page, publicPage }) => {
  const older = filesOf({ date: '2026-12-08', commit: '2b20650', timeline: timelineOf({ steps, caseTitle: 'The older one' }) })
  const newer = filesOf({ commit: '3e91e25', timeline: timelineOf({ steps, caseTitle: 'The newer one' }) })
  await page.goto(publicPage)
  await drop(page, uploadOf(older, newer))

  await expect(page.getByRole('heading', { name: 'Several recordings' })).toBeVisible()
  await expect(page.locator('#sets button')).toHaveCount(2)
  await page.locator('#sets').getByRole('button', { name: older.base }).click()
  await expect(page.locator('#title')).toHaveText('The older one')
})

test('a file of no recording is refused', async ({ page, publicPage }) => {
  await page.goto(publicPage)
  await page.locator('#files').setInputFiles([{ name: 'notes.log.json', mimeType: 'application/json', buffer: Buffer.from('{}') }])
  await expect(page.getByRole('alert')).toContainText('None of the files is part of a recording')
})

test('the keys work while a checkbox or a button has the focus, which keeps its Space', async ({ page, publicPage, video }) => {
  await page.goto(publicPage)
  await page.locator('#files').setInputFiles(uploadOf(await recording(video)))
  await page.getByLabel('Actions in the steps').click()
  await page.keyboard.press('n')
  await expect(current(page)).toHaveText('Open the machines')
  await page.keyboard.press('Space')
  await expect(page.getByLabel('Actions in the steps')).not.toBeChecked()
  expect(await page.locator('#video').evaluate(node => node.paused)).toBe(true)

  await page.locator('#speed').focus()
  await page.keyboard.press('n')
  await expect(current(page)).toHaveText('Open the machines')
})

test('the speed stays when another recording opens', async ({ page, publicPage, video }) => {
  const player = page.locator('#video')
  await page.goto(publicPage)
  await page.locator('#files').setInputFiles(uploadOf(await recording(video)))
  await page.locator('#speed').selectOption('2')
  await expect.poll(() => player.evaluate(node => node.playbackRate)).toBe(2)

  await page.locator('#files').setInputFiles(uploadOf(await recording(video, { timeline: { caseTitle: 'Another case' } })))
  await expect(page.locator('#title')).toHaveText('Another case')
  await expect.poll(() => player.evaluate(node => node.readyState)).toBeGreaterThan(0)
  expect(await player.evaluate(node => node.playbackRate)).toBe(2)
  await expect(page.locator('#speed')).toHaveValue('2')
})

test('the review names a case of repository mode by its own id', async ({ page, publicPage }) => {
  const timeline = timelineOf({ steps, caseId: 'SCH-TYP-06', system: 'Repository' })
  const review = {
    schema: '42.ui-automation.review.v1',
    cases: [{ id: 'SCH-TYP-06', title: 'A type is restored', verdict: 'covered', steps: [{ number: 2, action: 'Create a machine', verdict: 'covered' }] }],
  }
  await page.goto(publicPage)
  await page.locator('#files').setInputFiles(uploadOf(filesOf({ caseId: 'SCH-TYP-06', commit: '3e91e25', timeline, review })))
  await page.getByRole('tab', { name: 'Review' }).click()
  await expect(page.locator('#review h3')).toContainText('SCH-TYP-06 · A type is restored')
  await expect(page.locator('#review h3')).not.toContainText('TC-')
  await page.locator('#review').getByRole('button', { name: /^Step 2/ }).click()
  await page.getByRole('tab', { name: 'Steps' }).click()
  await expect(current(page)).toHaveText('Create a machine')
})
