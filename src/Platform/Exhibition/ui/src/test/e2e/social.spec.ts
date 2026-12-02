import { expect, test, type Locator, type Page } from '@playwright/test'
import { appMain, expectAccessible, openTenant, settingRow, tenantBand, tenantLink } from './support'

// ScorpioSlack (spec 3.6 and 5.5), on the mock: the two channels of Globex as their configuration makes them, the
// three actions with the application's own answers, and the two scenarios that change what the channels do.

const doomsdayUx = 'exe.globex.social.doomsday-ux'
const talentAcquisition = 'exe.globex.social.talent-acquisition'

const doomsdayTitle = 'ScorpioSlack for Doomsday Device UX'
const talentTitle = 'ScorpioSlack for Talent Acquisition'

/** A change of the mock's stage reaches the page with the next poll: ten seconds at most, three while it is live. */
const afterAPoll = { timeout: 20_000 }

// A test that waits for a poll or two and then asks axe has little left of the default thirty seconds on a busy
// machine.
test.describe.configure({ timeout: 60_000 })

const countdown = (page: Page) => appMain(page).locator('[data-test="social-countdown"]')
const channel = (page: Page) => appMain(page).locator('[data-test="social-channel"]')
const gifs = (page: Page) => appMain(page).locator('[data-test="social-gifs"]')
const poll = (page: Page) => appMain(page).locator('[data-test="social-poll"]')

const message = (page: Page, id: string) => channel(page).locator(`button[data-message="${id}"]`)
const sticker = (page: Page, gif: string) => gifs(page).locator(`button[data-gif="${gif}"]`)
const option = (page: Page, letter: string) => poll(page).locator(`button[data-option="${letter}"]`)
/** The small print of a setting beside the part that it decides. */
const setting = (part: Locator, path: string) => part.locator(`[data-setting="${path}"]`)
const notice = (part: Locator) => part.locator('[data-test="act-notice"]')

async function openDoomsdayUx(page: Page): Promise<void> {
  await openTenant(page, 'social', { tenant: doomsdayUx, title: doomsdayTitle })
  // The canned messages come with GET /api/app, a moment after the tenants.
  await expect(channel(page).locator('button[data-message]')).toHaveCount(5)
}

test('a channel shows what its configuration says, each part beside the setting that decides it', async ({ page }) => {
  await openDoomsdayUx(page)

  await expect(appMain(page).getByRole('heading', { level: 3 })).toHaveText([
    'The countdown',
    '#doomsday-device-ux',
    'Team-building GIFs',
    'The poll',
  ])

  // The countdown: the title, a clock that runs on the application's time, the message.
  await expect(countdown(page).locator('[data-test="countdown-title"]')).toHaveText('East Coast takeover')
  await expect(countdown(page).getByRole('timer', { name: 'Time left' })).toBeVisible()
  await expect(countdown(page).locator('[data-part="days"]')).toHaveText(/^[67]days$/)
  await expect(countdown(page)).toContainText('Only 7 days to go! (It is always 7 days to go.)')
  const seconds = countdown(page).locator('[data-part="seconds"]')
  const first = await seconds.textContent()
  await expect(seconds).not.toHaveText(first!, { timeout: 5000 })

  // The channel: its name and members, the default channels as scenery, what is pinned, who says hello.
  await expect(channel(page).locator('[data-test="channel-members"]')).toHaveText('12 members')
  const sidebar = channel(page).locator('[data-test="channel-sidebar"]')
  await expect(sidebar.getByRole('listitem')).toHaveCount(6)
  await expect(sidebar.locator('[aria-current="true"]')).toContainText('#doomsday-device-ux')
  await expect(sidebar.locator('a, button')).toHaveCount(0)
  await expect(channel(page).locator('[data-test="channel-pinned"]')).toContainText(
    'Every doomsday device needs at least 4 cupholders.',
  )
  await expect(channel(page).locator('[data-test="message-welcome"]')).toContainText('Help yourself to a cookie.')
  await expect(channel(page).locator('[data-test="message-icebreaker"]')).toContainText(
    'Rate this launch button from 1 to apocalypse.',
  )

  // Nothing to type into: every action takes a fixed input.
  await expect(appMain(page).locator('input, textarea, select, [contenteditable]')).toHaveCount(0)

  // The paths of the small print are the paths of "What the platform says".
  for (const [part, path] of [
    [countdown(page), 'countdown.title'],
    [channel(page), 'moderation.profanityFilter'],
    [channel(page), 'messages.maxLength'],
    [gifs(page), 'gifs.quotaPerDay'],
    [poll(page), 'poll.question'],
  ] as const) {
    await expect(setting(part, path).locator('[data-test="path"]')).toHaveText(path)
  }
  await expect(settingRow(page, 'channel').locator('[data-test="value"]')).toHaveText('#doomsday-device-ux')
})

test('a message, a GIF and a vote each get the answer of the application', async ({ page }) => {
  await openDoomsdayUx(page)
  await expect(channel(page).locator('[data-test="channel-empty"]')).toBeVisible()

  // A message: one of the canned ones, posted as written.
  await message(page, 'cookies').click()
  const posted = channel(page).locator('[data-test="message"]')
  await expect(posted).toHaveCount(1)
  await expect(posted.locator('[data-test="message-text"]')).toHaveText(
    'Good morning, Cypress Creek! There are fresh cookies in the kitchen. Take two.',
  )
  await expect(posted.locator('[data-test="message-reaction"]')).toContainText('🦂')
  await expect(channel(page).locator('[data-test="post-result"]')).toContainText('Posted in #doomsday-device-ux.')
  await expect(channel(page).locator('[data-test="channel-empty"]')).toHaveCount(0)

  // The rude one: the profanity filter of the workspace is on, so it arrives masked.
  await expect(message(page, 'submarine').locator('[data-test="rude"]')).toHaveText('rude')
  await expect(message(page, 'submarine')).toContainText('the filter will mask it')
  await message(page, 'submarine').click()
  await expect(posted).toHaveCount(2)
  await expect(posted.nth(1).locator('[data-test="message-text"]')).toHaveText(
    'Which ********** parked a submarine in my spot again?',
  )
  await expect(posted.nth(1).locator('[data-test="message-masked"]')).toHaveText('masked by the filter')
  await expect(channel(page).locator('[data-test="post-result"]')).toContainText(
    'The profanity filter masked a word of it.',
  )

  // A GIF: a drawn sticker, counted against the quota of the channel.
  await expect(gifs(page).locator('[data-test="gif-standing"]')).toHaveText('0 of 10 today')
  await sticker(page, 'volcano-high-five').click()
  await expect(gifs(page).locator('[data-test="gif-standing"]')).toHaveText('1 of 10 today')
  const gif = gifs(page).locator('[data-test="gif-result"]')
  await expect(gif).toContainText('Posted: Volcano high five.')
  await expect(gif).toContainText('Rated pg. That is 1 of 10 today, 9 left.')
  await expect(gif.locator('svg[data-sticker="volcano-high-five"]')).toBeVisible()
  await expect(appMain(page).locator('img')).toHaveCount(0)

  // A vote: one per visitor, and a second one moves it.
  await expect(poll(page).locator('[data-test="poll-question"]')).toHaveText('Big red button or friendly teal toggle?')
  await option(page, 'a').click()
  await expect(option(page, 'a')).toHaveAttribute('aria-pressed', 'true')
  await expect(poll(page).locator('[data-test="poll-result"]')).toHaveText(
    'Your vote is in. Hank Scorpio reads every one of them. He has people for that.',
  )
  await option(page, 'b').click()
  await expect(option(page, 'b')).toHaveAttribute('aria-pressed', 'true')
  await expect(option(page, 'a')).toHaveAttribute('aria-pressed', 'false')
  await expect(poll(page).locator('[data-test="poll-result"]')).toHaveText(
    'Vote changed. Nobody at Globex will ask why.',
  )

  // The application keeps it for the session: a reload shows the same channel.
  await page.reload()
  await expect(channel(page).locator('[data-test="message"]')).toHaveCount(2)
  await expect(gifs(page).locator('[data-test="gif-standing"]')).toHaveText('1 of 10 today')
  await expect(option(page, 'b')).toHaveAttribute('aria-pressed', 'true')
})

test('the eleventh GIF of the day is refused, in the words of the application', async ({ page }) => {
  await openDoomsdayUx(page)

  for (let count = 1; count <= 10; count++) {
    await sticker(page, 'thumbs-up').click()
    await expect(gifs(page).locator('[data-test="gif-standing"]')).toHaveText(`${count} of 10 today`)
  }
  await expect(gifs(page).locator('[data-test="gif-gate"]')).toHaveText('Used up')
  await expect(gifs(page).locator('[data-test="gif-hint"]')).toContainText('The quota of today is used up.')

  await sticker(page, 'thumbs-up').click()

  await expect(notice(gifs(page))).toHaveAttribute('data-kind', 'refused')
  await expect(notice(gifs(page))).toContainText('The configuration says no')
  await expect(notice(gifs(page))).toContainText(
    'The GIF quota of this channel is 10 a day, and you have posted 10. Use your words until tomorrow.',
  )
  await expect(gifs(page).locator('[data-test="gif-standing"]')).toHaveText('10 of 10 today')
})

test('the other channel has its own members, pinned messages and quota, and no poll', async ({ page }) => {
  await openDoomsdayUx(page)
  await sticker(page, 'thumbs-up').click()
  await expect(gifs(page).locator('[data-test="gif-result"]')).toBeVisible()

  await tenantLink(page, talentAcquisition).click()
  await expect(tenantBand(page).getByRole('heading')).toHaveText(talentTitle)

  await expect(channel(page).getByRole('heading', { level: 3 })).toHaveText('#welcome-to-cypress-creek')
  await expect(channel(page).locator('[data-test="channel-members"]')).toHaveText('64 members')
  await expect(channel(page).locator('[data-test="channel-pinned"]').getByRole('listitem')).toHaveCount(2)
  // The channel is one of the workspace's defaults: it is marked in its place in the list.
  await expect(channel(page).locator('[data-test="channel-sidebar"]').getByRole('listitem')).toHaveCount(5)
  await expect(channel(page).locator('[data-test="sidebar-current"]')).toContainText('#welcome-to-cypress-creek')
  await expect(channel(page).locator('[data-test="message-icebreaker"]')).toContainText(
    'Two truths and a doomsday device.',
  )

  // Its own count and its own quota; the answer of the other channel stayed there.
  await expect(gifs(page).locator('[data-test="gif-standing"]')).toHaveText('0 of 50 today')
  await expect(gifs(page).locator('[data-test="gif-result"]')).toHaveCount(0)
  await sticker(page, 'evil-laugh-but-friendly').click()
  await expect(gifs(page).locator('[data-test="gif-result"]')).toContainText('That is 1 of 50 today, 49 left.')

  // No poll in the configuration: one quiet sentence, nothing to press.
  await expect(poll(page).locator('[data-test="poll-none"]')).toHaveText('This channel runs no poll. Nobody asked.')
  await expect(poll(page).getByRole('button')).toHaveCount(0)

  await tenantLink(page, doomsdayUx).click()
  await expect(tenantBand(page).getByRole('heading')).toHaveText(doomsdayTitle)
  await expect(gifs(page).locator('[data-test="gif-standing"]')).toHaveText('1 of 10 today')
  await expect(poll(page).locator('[data-test="poll-question"]')).toBeVisible()
})

test('west-coast moves the countdown of both channels, without a reload', async ({ page }) => {
  await openDoomsdayUx(page)
  await expect(countdown(page).locator('[data-test="countdown-title"]')).toHaveText('East Coast takeover')

  // Another visitor plays west-coast: one key/value pair changes, and both AppUsages resolve to another title.
  expect(await page.evaluate(() => window.exhibitionMock!.startRunAsOther('west-coast'))).toBe(true)

  await expect(countdown(page).locator('[data-test="countdown-title"]')).toHaveText('West Coast takeover', afterAPoll)
  const title = setting(countdown(page), 'countdown.title')
  await expect(title).toHaveAttribute('data-marked', 'true')
  await expect(title.locator('[data-test="mark"]')).toHaveText('changed, was East Coast takeover')
  await expect(settingRow(page, 'countdown.title').locator('[data-test="value"]')).toHaveText('West Coast takeover')
  // The clock goes on: it is still seven days away, as always.
  await expect(countdown(page).locator('[data-part="days"]')).toHaveText(/^[67]days$/)

  await tenantLink(page, talentAcquisition).click()
  await expect(tenantBand(page).getByRole('heading')).toHaveText(talentTitle)
  await expect(countdown(page).locator('[data-test="countdown-title"]')).toHaveText('West Coast takeover')
})

test('gif-freeze freezes the GIFs of #doomsday-device-ux only', async ({ page }) => {
  await openDoomsdayUx(page)
  await sticker(page, 'thumbs-up').click()
  await expect(gifs(page).locator('[data-test="gif-standing"]')).toHaveText('1 of 10 today')

  // Another visitor plays gif-freeze: the quota of this one AppUsage goes to zero.
  expect(await page.evaluate(() => window.exhibitionMock!.startRunAsOther('gif-freeze'))).toBe(true)

  await expect(gifs(page).locator('[data-test="gif-gate"]')).toHaveText('Frozen', afterAPoll)
  // One quota on the panel, in words: the answer of the earlier GIF, which quoted the quota of ten, went with it.
  await expect(gifs(page).locator('[data-test="gif-standing"]')).toHaveText('No GIFs today')
  await expect(gifs(page).locator('[data-test="gif-before-freeze"]')).toHaveText('You posted 1 before the freeze.')
  await expect(gifs(page).locator('[data-test="gif-result"]')).toHaveCount(0)
  await expect(gifs(page)).not.toContainText('of 10 today')
  const quota = setting(gifs(page), 'gifs.quotaPerDay')
  await expect(quota.locator('[data-test="setting-value"]')).toHaveText('0')
  await expect(quota.locator('[data-test="mark"]')).toHaveText('changed, was 10')
  await expect(gifs(page).locator('[data-test="gif-frozen"]')).toHaveCount(3)
  await expect(gifs(page).locator('[data-test="gif-hint"]')).toContainText('ScorpioSlack refuses every GIF.')

  // The page refuses nothing itself: the sticker is still a button, and the refusal is the application's.
  await sticker(page, 'volcano-high-five').click()
  await expect(notice(gifs(page))).toHaveAttribute('data-kind', 'refused')
  await expect(notice(gifs(page))).toContainText(
    'The GIF quota of this channel is 0 a day. No GIFs until the doomsday device ships.',
  )
  // A screen reader hears the refusal in the live region of the layout, which was in the page before the answer.
  await expect(page.locator('[data-test="change-announcer"]')).toContainText(
    'The configuration says no. The GIF quota of this channel is 0 a day. No GIFs until the doomsday device ships.',
  )

  // Nothing that the other channel inherits has changed: it posts on.
  await tenantLink(page, talentAcquisition).click()
  await expect(tenantBand(page).getByRole('heading')).toHaveText(talentTitle)
  await expect(gifs(page).locator('[data-test="gif-gate"]')).toHaveText('Open')
  await sticker(page, 'volcano-high-five').click()
  await expect(gifs(page).locator('[data-test="gif-result"]')).toContainText('That is 1 of 50 today, 49 left.')
})

test('the keyboard reaches every action, and keeps its place after one', async ({ page }) => {
  await openDoomsdayUx(page)

  await message(page, 'hammock').focus()
  await page.keyboard.press('Enter')
  await expect(channel(page).locator('[data-test="message"]')).toHaveCount(1)
  // The button was held while the application answered, not disabled: the focus is still on it.
  await expect(message(page, 'hammock')).toBeFocused()
  await page.keyboard.press('Tab')
  await expect(message(page, 'cupholders')).toBeFocused()

  await sticker(page, 'thumbs-up').focus()
  await page.keyboard.press('Space')
  await expect(gifs(page).locator('[data-test="gif-standing"]')).toHaveText('1 of 10 today')
  await page.keyboard.press('Space')
  await expect(gifs(page).locator('[data-test="gif-standing"]')).toHaveText('2 of 10 today')
  await page.keyboard.press('Tab')
  await expect(sticker(page, 'volcano-high-five')).toBeFocused()

  await option(page, 'b').focus()
  await page.keyboard.press('Enter')
  await expect(option(page, 'b')).toHaveAttribute('aria-pressed', 'true')
  await expect(option(page, 'b')).toBeFocused()
})

test('the clock has its still forms: no seconds under reduced motion, and it stands while updates are paused', async ({
  page,
}) => {
  await page.emulateMedia({ reducedMotion: 'reduce' })
  await openDoomsdayUx(page)
  const clock = countdown(page).getByRole('timer', { name: 'Time left' })

  // A visitor who asked for less motion gets a clock that changes once a minute.
  await expect(clock.locator('[data-part]')).toHaveCount(3)
  await expect(clock.locator('[data-part="seconds"]')).toHaveCount(0)

  await page.emulateMedia({ reducedMotion: 'no-preference' })
  const seconds = clock.locator('[data-part="seconds"]')
  await expect(seconds).toBeVisible()

  await page.getByRole('button', { name: 'Pause updates' }).click()
  await expect(countdown(page).locator('[data-test="countdown-standing"]')).toHaveText(
    'The clock stands while updates are paused.',
  )
  const stood = await seconds.textContent()
  await page.waitForTimeout(2500)
  await expect(seconds).toHaveText(stood!)

  await page.getByRole('button', { name: 'Resume updates' }).click()
  await expect(countdown(page).locator('[data-test="countdown-standing"]')).toHaveCount(0)
  await expect(seconds).not.toHaveText(stood!, { timeout: 5000 })
})

test('a failed call is said in the panel it was made from, and a later one works', async ({ page }) => {
  await openDoomsdayUx(page)
  await page.evaluate(() => window.exhibitionMock!.appDown('social'))

  await sticker(page, 'thumbs-up').click()

  await expect(notice(gifs(page))).toHaveAttribute('data-kind', 'failed')
  await expect(notice(gifs(page))).toContainText('That did not work')
  await expect(gifs(page).locator('[data-test="gif-standing"]')).toHaveText('0 of 10 today')
  await expect(notice(channel(page))).toHaveCount(0)

  await page.evaluate(() => window.exhibitionMock!.appDown('social', false))
  await sticker(page, 'thumbs-up').click()
  await expect(gifs(page).locator('[data-test="gif-result"]')).toContainText('That is 1 of 10 today, 9 left.')
  await expect(notice(gifs(page))).toHaveCount(0)
})

for (const colorScheme of ['light', 'dark'] as const) {
  test.describe(`${colorScheme}: ScorpioSlack`, () => {
    test.use({ colorScheme })

    test('has no serious accessibility violations, before and after each action', async ({ page }) => {
      await openDoomsdayUx(page)
      await expectAccessible(page)

      await message(page, 'cookies').click()
      await message(page, 'submarine').click()
      await expect(channel(page).locator('[data-test="message"]')).toHaveCount(2)
      await sticker(page, 'evil-laugh-but-friendly').click()
      await expect(gifs(page).locator('[data-test="gif-result"]')).toBeVisible()
      await option(page, 'a').click()
      await expect(poll(page).locator('[data-test="poll-result"]')).toBeVisible()

      await expectAccessible(page)
    })

    test('has no serious accessibility violations in the channel without a poll', async ({ page }) => {
      await openTenant(page, 'social', { tenant: talentAcquisition, title: talentTitle })
      await expect(channel(page).locator('button[data-message]')).toHaveCount(5)
      await sticker(page, 'thumbs-up').click()
      await expect(gifs(page).locator('[data-test="gif-bar"]')).toBeVisible()

      await expectAccessible(page)
    })

    test('has no serious accessibility violations while a scenario marks its values and a GIF is refused', async ({
      page,
    }) => {
      await openDoomsdayUx(page)

      await page.evaluate(() => window.exhibitionMock!.startRunAsOther('gif-freeze'))
      await expect(setting(gifs(page), 'gifs.quotaPerDay').locator('[data-test="mark"]')).toBeVisible(afterAPoll)
      await sticker(page, 'thumbs-up').click()
      await expect(notice(gifs(page))).toBeVisible()
      await expectAccessible(page)
    })

    test('has no serious accessibility violations while the countdown is marked', async ({ page }) => {
      await openDoomsdayUx(page)

      await page.evaluate(() => window.exhibitionMock!.startRunAsOther('west-coast'))
      await expect(setting(countdown(page), 'countdown.title').locator('[data-test="mark"]')).toBeVisible(afterAPoll)
      await expectAccessible(page)
    })
  })
}
