// @vitest-environment node
import { readFile } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { beforeAll, describe, expect, it } from 'vitest'
import { agreementLinks, exhibitionFacts } from '@/utils/wizard'

// The wording about hosting and sign-in has two places: the onboarding of the admin UI and this wizard
// (docs/Platform/Deployment/decisions.md says to change them together). A link, its label or the hosting sentence
// that changes in the admin UI's file fails here until the wizard follows.
const adminOnboarding = fileURLToPath(
  new URL('../../../../../../ui.admin/src/app/utils/onboarding.ts', import.meta.url),
)

describe('the wording that the wizard shares with the admin UI', () => {
  let onboarding: string

  beforeAll(async () => {
    onboarding = await readFile(adminOnboarding, 'utf8')
  })

  it('has every link of the wizard, with its label', () => {
    const links = [
      ...exhibitionFacts.flatMap((fact) => fact.links),
      agreementLinks.license,
      agreementLinks.dataProcessing,
    ]

    for (const link of links) {
      expect(onboarding, link.label).toContain(`label: '${link.label}'`)
      expect(onboarding, link.label).toContain(`to: '${link.to}'`)
    }
  })

  it('has the sentence about where the data is, word for word', () => {
    expect(onboarding).toContain(exhibitionFacts[0]!.text)
  })

  it('says the same about WorkOS: what it processes, and that 2S alone decides the access', () => {
    expect(onboarding).toContain('It processes only their name, email, IP address and session data')
    expect(onboarding).toContain('2S alone decides what you may do')
    expect(onboarding).toContain("region: 'USA'")
    expect(exhibitionFacts[1]!.text).toBe(
      'WorkOS (USA) signs you in and processes only your name, email, IP address and session data; 2S alone decides what you may do.',
    )
  })
})
