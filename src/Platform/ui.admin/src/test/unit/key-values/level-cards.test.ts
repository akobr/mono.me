import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { h } from 'vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import type { KeyValuePolicy, KeyValueProtection } from '@42for.net/2splatform.sdk'
import ByokCard from '@/components/secrets/ByokCard.vue'
import RecipientsCard from '@/components/secrets/RecipientsCard.vue'
import SecretsKeysCard from '@/components/secrets/SecretsKeysCard.vue'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, saveDb } from '@/mock/db'
import type { MockPlan } from '@/mock/features'
import { mountScreen, setShowNotOffered, settle } from '../../helpers'

// The customer key and the recipients in Settings while their level can't be used for new secrets (424-458): the cards
// say why, and hide nothing that is saved.

const server = setupServer(...mockHandlers)
const mounted: { host: { unmount: () => void } }[] = []
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  mounted.splice(0).forEach((view) => view.host.unmount())
  server.resetHandlers()
  setShowNotOffered(undefined)
  document.body.innerHTML = ''
})
afterAll(() => server.close())

const byok = { KeyUri: 'https://acme.vault.azure.net/keys/kek', TenantId: 'tenant-1', Health: 'Healthy' } as const
const recipients = [{ Id: 'invoicing-api', Name: 'Invoicing', IsEnabled: true }]

function arrange(plan: MockPlan | undefined, off: KeyValueProtection[] = []) {
  const db = loadDb()
  db.plans = plan && { acme: plan }
  db.turnedOffProtections = off
  saveDb(db)
}
const free = (): MockPlan => ({ IntroducedAt: new Date().toISOString() })

async function mountCards(policy: KeyValuePolicy) {
  const Cards = {
    setup: () => () => [
      h(ByokCard, { policy, editable: true }),
      h(RecipientsCard, {
        recipients: policy.Recipients ?? [],
        editable: true,
        allowed: !!policy.AllowedProtections?.includes('Hyok'),
      }),
    ],
  }
  const view = await mountScreen(Cards, {}, { path: '/acme/billing/settings', accessMap: { 'acme.billing': 'Owner' } })
  mounted.push(view)
  await settle(8)
}

const text = () => (document.body.textContent ?? '').replaceAll(/\s+/g, ' ')
const button = (label: string) =>
  [...document.querySelectorAll('button')].find((entry) => entry.textContent?.trim() === label)
const input = (placeholder: string) => document.querySelector<HTMLInputElement>(`input[placeholder^="${placeholder}"]`)!

describe('the cards of the customer key and the recipients', () => {
  it('say that the plan leaves the levels out, and keep showing what is saved', async () => {
    arrange(free())
    await mountCards({ AllowedProtections: ['Public', 'Standard', 'Byok', 'Hyok'], Byok: byok, Recipients: recipients })

    expect(text()).toContain('No new secret can use BYOK')
    expect(text()).toContain('No new secret can use HYOK')
    expect(text()).toContain(
      "The plan of the organization doesn't include it. Its secrets keep working, but no new secret can have it.",
    )
    expect(input('https://my-vault').value).toBe(byok.KeyUri)
    expect(text()).toContain('Healthy')
    expect(text()).toContain('Invoicing')
    // the API still checks the key of existing secrets
    expect(button('Verify')!.disabled).toBe(false)
    expect(button('Add recipient')).toBeTruthy()
  })

  it('verify no key while the deployment does not offer the level', async () => {
    arrange(undefined, ['Byok'])
    await mountCards({ AllowedProtections: ['Public', 'Standard'], Byok: byok, Recipients: recipients })

    expect(text()).toContain("This deployment doesn't offer it. What is saved here stays.")
    expect(text()).not.toContain('No new secret can use HYOK')
    expect(input('https://my-vault').value).toBe(byok.KeyUri)
    expect(button('Verify')!.disabled).toBe(true)
  })

  it.each([
    ['every level can be used', () => HttpResponse.json({ Organization: 'acme', SecretProtections: [] })],
    ['nothing is known about the levels', () => HttpResponse.json({ Message: 'No.' }, { status: 404 })],
  ])('say nothing while %s', async (_, answer) => {
    arrange(free())
    server.use(http.get('*/features', answer))
    await mountCards({ AllowedProtections: ['Public', 'Standard', 'Byok', 'Hyok'], Byok: byok, Recipients: recipients })

    expect(text()).not.toContain('No new secret can use')
    expect(button('Verify')!.disabled).toBe(false)
  })
})

describe('the key-encryption keys', () => {
  async function mountKeys(policy: KeyValuePolicy) {
    const view = await mountScreen(
      SecretsKeysCard,
      { policy, editable: true },
      { path: '/acme/billing/settings', accessMap: { 'acme.billing': 'Owner' } },
    )
    mounted.push(view)
    await settle(8)
  }
  const standard: KeyValuePolicy = { AllowedProtections: ['Public', 'Standard'] }
  const allowed: KeyValuePolicy = { AllowedProtections: ['Public', 'Standard', 'Hsm'] }
  const withKey: KeyValuePolicy = { ...standard, Hsm: { Key: { KeyId: 'https://acme.vault.azure.net/keys/hsm/1' } } }

  it.each([
    ['is offered', false, [], standard, true],
    ['is not offered, which the deployment shows', undefined, ['Hsm'], standard, true],
    ['is not offered, which the deployment leaves out', false, ['Hsm'], standard, false],
    ['is not offered, but the project allows it', false, ['Hsm'], allowed, true],
    ['is not offered, but the project has its key', false, ['Hsm'], withKey, true],
  ] as [string, boolean | undefined, KeyValueProtection[], KeyValuePolicy, boolean][])(
    'of HSM, when the level %s (424-607)',
    async (_, show, off, policy, shown) => {
      setShowNotOffered(show)
      arrange(undefined, off)
      await mountKeys(policy)

      expect(text()).toContain('Standard')
      expect(text().includes('HSM')).toBe(shown)
    },
  )
})
