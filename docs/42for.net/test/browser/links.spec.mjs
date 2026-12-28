// The addresses of recordings: opened, followed by the browser's Back, copied, and told apart from what cannot be opened.
import { click, filesOf, timelineOf, visible } from './support/recordings.mjs'
import { expect, test, uploadOf } from './support/site.mjs'

const steps = [
  { title: 'Open the machines', expected: 'The list shows them.', events: [click('link "Machines"'), visible('heading "Machines"')] },
  { title: 'Delete the machine', expected: 'It is gone.', events: [click('button "Delete"'), visible('text "No machines"')] },
]
const setOf = (options, title) => filesOf({ ...options, timeline: timelineOf({ steps, caseTitle: title }) })
const older = setOf({ date: '2026-12-08', commit: '2b20650', video: Buffer.from('no video') }, 'The older one')
const newer = setOf({ commit: '3e91e25', video: Buffer.from('no video') }, 'The newer one')
const uploading = setOf({ date: '2026-12-25', commit: 'e9d67c1' }, 'Without its video')
const cases = [{ id: 12, title: 'Machines are listed' }, { id: 13, title: 'Machines are deleted' }]
const current = page => page.locator('#steps .step.current .name')
const hash = page => new URL(page.url()).hash

test('a link opens its recording at its step', async ({ page, testinySite }) => {
  const url = await testinySite({ cases, sets: [older, newer] })
  await page.goto(`${url}#2SP/TC-12/20261208-2b20650/step-2`)
  await expect(page.locator('#title')).toHaveText('The older one')
  await expect(current(page)).toHaveText('Delete the machine')
  expect(hash(page)).toBe('#2SP/TC-12/20261208-2b20650/step-2')
})

test('a link to a case opens its newest whole recording', async ({ page, testinySite }) => {
  const url = await testinySite({ cases, sets: [older, newer, uploading] })
  await page.goto(`${url}#1/12`)
  await expect(page.locator('#title')).toHaveText('The newer one')
})

test('the address follows the viewer, and Back opens what was there before', async ({ page, testinySite }) => {
  const url = await testinySite({ cases, sets: [older, newer, uploading] })
  await page.goto(url)
  await page.locator('#source-query').fill('TC-12')
  await page.getByRole('button', { name: 'Find' }).click()
  await page.locator('#source-cases button').click()
  await expect(page.locator('#source-sets button.set').nth(0)).toContainText('no video')
  await expect(page.locator('#source-sets button.set').nth(1)).not.toContainText('no video')

  await page.locator('#source-sets button.set', { hasText: '3e91e25' }).click()
  await expect(page.locator('#title')).toHaveText('The newer one')
  expect(hash(page)).toBe('#2SP/TC-12/20261224-3e91e25/preparation')
  await page.keyboard.press('n')
  expect(hash(page)).toBe('#2SP/TC-12/20261224-3e91e25/step-1')

  await page.locator('#to-source').click()
  await expect(page.locator('#source')).toBeVisible()
  expect(hash(page)).toBe('')
  await page.locator('#source-sets button.set', { hasText: '2b20650' }).click()
  await expect(page.locator('#title')).toHaveText('The older one')

  await page.goBack()
  await expect(page.locator('#source')).toBeVisible()
  await page.goBack()
  await expect(page.locator('#title')).toHaveText('The newer one')
  await expect(current(page)).toHaveText('Open the machines')
})

test('a search and a case of its list end a link that is still looked up', async ({ page, testinySite }) => {
  const other = filesOf({ caseId: '13', commit: '3e91e25', timeline: timelineOf({ steps, caseId: '13', caseTitle: 'Another case' }) })
  const url = await testinySite({ cases, sets: [older, newer, other] })
  const held = []
  await page.route(/testiny\/cases\?.*q=TC-12$/, route => held.push(route))
  const isAsked = count => expect.poll(() => held.length).toBe(count)
  const release = async () => {
    await held.at(-1).continue()
    await page.waitForTimeout(300)
    await expect(page.locator('#player')).toBeHidden()
  }

  await page.goto(`${url}#2SP/TC-12/20261208-2b20650`)
  await isAsked(1)
  await page.locator('#source-query').fill('13')
  await page.getByRole('button', { name: 'Find' }).click()
  await expect(page.locator('#source-cases button')).toHaveText([/TC-13/])
  await release()
  await expect(page.locator('#source-sets button')).toHaveCount(0)

  await page.evaluate(() => {
    location.hash = '#2SP/TC-12/20261224-3e91e25'
  })
  await isAsked(2)
  await page.locator('#source-cases button').click()
  await expect(page.locator('#source-status')).toHaveText(/^TC-13 · .*: 1 recording/)
  await release()
  await expect(page.locator('#source-status')).toHaveText(/^TC-13/)
})

test('the link is copied in its full form', async ({ page, context, store, storeSite }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write'])
  await store.add('SCH-TYP-06', filesOf({ caseId: 'SCH-TYP-06', commit: '3a6b6db', variant: 'two-words', timeline: timelineOf({ steps, caseId: 'SCH-TYP-06', caseTitle: 'A type is restored' }) }))
  await page.goto(`${storeSite}#~/sch-typ-06`)
  await expect(page.locator('#title')).toHaveText('A type is restored')
  await page.keyboard.press('n')
  await page.getByRole('button', { name: 'Copy link' }).click()
  await expect(page.getByText('Copied.')).toBeVisible()
  expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(`${storeSite}#~/SCH-TYP-06/20261224-3a6b6db-two_words/step-1`)
})

test('a link that cannot be opened says why', async ({ page, testinySite }) => {
  const url = await testinySite({ cases, sets: [newer] })
  const linked = page.locator('#linked')
  const open = async link => {
    await page.goto('about:blank')
    await page.goto(url + link)
  }

  await open('#something else')
  await expect(linked).toContainText('is not a link to a recording')
  await expect(linked).toContainText('#2SP/TC-166/compare')
  await open('#OTHER/TC-12')
  await expect(linked).toContainText('offers no project OTHER')
  await open('#2SP/TC-99')
  await expect(linked).toContainText('There is no TC-99 of 2SP')
  await open('#2SP/TC-13')
  await expect(linked).toContainText('TC-13 of 2SP has no recording')
  await open('#2SP/TC-12/20260101-1234567')
  await expect(linked).toContainText('has no recording 20260101-1234567')
  await expect(page.locator('#source-sets button.set')).toHaveCount(1)
  await open('#~/SCH-TYP-06')
  await expect(linked).toContainText('--store folder:')
  await open('#2SP/TC-12/20261224-3e91e25/step-9')
  await expect(page.locator('#notice')).toContainText('step-9')
})

test('the public page tells how to open a link', async ({ page, publicPage }) => {
  await page.goto(`${publicPage}#2SP/TC-166/20261224-3e91e25/step-3`)
  await expect(page.locator('#linked')).toContainText('A recording of TC-166 of 2SP')
  await expect(page.locator('#linked')).toContainText('npm run player')
  await expect(page.getByRole('link', { name: 'Open the link on this computer' })).toHaveAttribute('href', 'http://localhost:4180/tools/recording-player/#2SP/TC-166/20261224-3e91e25/step-3')
})

test('files of the viewer have no link', async ({ page, testinySite }) => {
  const url = await testinySite({ cases, sets: [newer] })
  await page.goto(`${url}#2SP/TC-12`)
  await expect(page.locator('#title')).toHaveText('The newer one')
  await page.locator('#files').setInputFiles(uploadOf(older))
  await expect(page.locator('#title')).toHaveText('The older one')
  expect(hash(page)).toBe('')
  await expect(page.getByRole('button', { name: 'Copy link' })).toBeHidden()
})
