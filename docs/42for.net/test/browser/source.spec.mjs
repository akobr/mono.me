// The page of the local helper: recordings of a store and of Testiny, found and opened.
import { click, damaged, filesOf, timelineOf, visible } from './support/recordings.mjs'
import { expect, test, uploadOf } from './support/site.mjs'

const steps = [{ title: 'Open the machines', expected: 'The list shows them.', events: [click('link "Machines"'), visible('heading "Machines"')] }]
const setOf = (options, title) => filesOf({ ...options, timeline: timelineOf({ steps, caseTitle: title }) })

test('a set of a recording store is found and opened', async ({ page, store, storeSite, video }) => {
  const timeline = timelineOf({ steps, caseId: 'SCH-TYP-06', caseTitle: 'A type is restored' })
  await store.add('SCH-TYP-06', filesOf({ caseId: 'SCH-TYP-06', commit: '3a6b6db', timeline, video: await video(timeline, [{ fromMs: 0, color: '#eeeeee' }]) }))
  await store.add('SCH-TYP-06', setOf({ caseId: 'SCH-TYP-06', date: '2026-12-08', commit: '2b20650' }, 'An older one'))
  await page.goto(storeSite)

  await expect(page.locator('#source')).toBeVisible()
  await page.getByRole('button', { name: 'Find' }).click()
  await page.locator('#source-cases').getByRole('button', { name: /SCH-TYP-06/ }).click()
  await page.locator('#source-sets').getByRole('button', { name: /^2026-12-24 · 3a6b6db/ }).click()

  await expect(page.locator('#title')).toHaveText('A type is restored')
  await expect.poll(() => page.locator('#video').evaluate(node => node.videoWidth)).toBe(640)
  await page.locator('#to-source').click()
  await expect(page.locator('#source-sets')).toBeVisible()
})

test('a recording of a Testiny case is found by its title and opened', async ({ page, testinySite }) => {
  const url = await testinySite({
    cases: [{ id: 12, title: 'Machines are listed' }, { id: 13, title: 'Machines are deleted' }],
    sets: [setOf({ commit: '3e91e25', video: Buffer.from('not played') }, 'Machines are listed')],
  })
  await page.goto(url)

  await expect(page.locator('#source-project')).toContainText('2SP')
  await page.locator('#source-query').fill('12')
  await page.keyboard.press('Enter')
  await page.locator('#source-cases').getByRole('button', { name: /TC-12/ }).click()
  await page.locator('#source-sets').getByRole('button', { name: /^2026-12-24 · 3e91e25/ }).click()
  await expect(page.locator('#title')).toHaveText('Machines are listed')
})

test('a file with something else in it than its schema says is told where it was chosen', async ({ page, store, storeSite }) => {
  const set = await store.add('12', damaged(setOf({ commit: '3e91e25' }, 'Machines are listed')))
  await page.goto(storeSite)
  await page.getByRole('button', { name: 'Find' }).click()
  await page.locator('#source-cases button').click()
  await page.locator('#source-sets button.set').click()
  await expect(page.locator('#source-status')).toContainText('case-12-20261224-3e91e25 cannot be shown')
  await page.locator('#files').setInputFiles(uploadOf(set))
  await expect(page.locator('#problem')).toContainText('case-12-20261224-3e91e25 cannot be shown')
  await expect(page.locator('#source-status')).toHaveText('12: 1 recording(s), the newest first.')
})

test('the public page asks no helper', async ({ page, publicPage }) => {
  const asked = []
  page.on('request', request => asked.push(new URL(request.url()).pathname))
  await page.goto(publicPage)
  await expect(page.getByRole('heading', { name: 'Watch a test recording' })).toBeVisible()
  await expect(page.locator('#source')).toBeHidden()
  expect(asked.filter(path => !/\.(js|css|png)$|\/$/.test(path))).toEqual([])
})
