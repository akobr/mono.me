// @vitest-environment node
import { readFile } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { beforeAll, describe, expect, it } from 'vitest'
import { exhibitionFacts, wizardTexts } from '@/utils/wizard'

// The wording about hosting and sign-in has two places: the onboarding of the admin UI and this wizard
// (docs/Platform/Deployment/decisions.md says to change them together), and so has the question about the agreements
// of a new account. A link, a label or a sentence that changes in the admin UI's files fails here until the wizard
// follows. The links of the agreements themselves are in neither: they come from the API.
const adminFile = (path: string) =>
  fileURLToPath(new URL(`../../../../../../ui.admin/src/app/${path}`, import.meta.url))

describe('the wording that the wizard shares with the admin UI', () => {
  let onboarding: string
  let agreements: string

  beforeAll(async () => {
    onboarding = await readFile(adminFile('utils/onboarding.ts'), 'utf8')
    agreements = await readFile(adminFile('utils/agreements.ts'), 'utf8')
  })

  it('has every link of the two facts, with its label', () => {
    const links = exhibitionFacts.flatMap((fact) => fact.links)

    expect(links).toHaveLength(3)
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

  it('names the documents of the agreements as the admin UI does', () => {
    const { customerLicense, dataProcessing, privacyPolicy } = wizardTexts.exhibition.agreements

    expect(agreements).toContain(`customerLicense: '${customerLicense}'`)
    expect(agreements).toContain(`dataProcessing: '${dataProcessing}'`)
    expect(agreements).toContain(`privacyPolicy: '${privacyPolicy}'`)
  })

  it('builds the line below the join of the same parts, with a start of its own', () => {
    const { lineStart, lineAnd, privacyPolicyStart, privacyPolicyEnd } = wizardTexts.exhibition.agreements

    expect(agreements).toContain(`and: '${lineAnd}'`)
    expect(agreements).toContain(`privacyPolicyStart: '${privacyPolicyStart}'`)
    expect(agreements).toContain(`privacyPolicyEnd: '${privacyPolicyEnd}'`)
    // The admin UI's wizard ends in two ways, and its line names both; this one has the join only.
    expect(agreements).toContain("start: 'By creating an organization or joining the exhibition, you agree to the'")
    expect(lineStart).toBe('By joining the exhibition, you agree to the')
  })

  it('asks how the person signs up, and their age, in the same words', () => {
    const { legend, business, consumer, age, missingAnswer, missingAge } = wizardTexts.exhibition.signUp

    expect(onboarding).toContain(`legend: '${legend}'`)
    expect(onboarding).toContain(`business: { label: '${business.label}', description: '${business.description}' }`)
    expect(onboarding).toContain(`consumer: { label: '${consumer.label}', description: '${consumer.description}' }`)
    expect(onboarding).toContain(`age: '${age}'`)
    expect(onboarding).toContain(`missingAnswer: '${missingAnswer}'`)
    expect(onboarding).toContain(`missingAge: '${missingAge}'`)
  })

  it('says the same about agreements that did not load, and about ones that changed', () => {
    const { notLoaded, retry, changed } = wizardTexts.exhibition.agreements

    // A sentence there, the title of an alert here.
    expect(onboarding).toContain(`agreementsNotLoaded: '${notLoaded}.'`)
    expect(onboarding).toContain(`retryAgreements: '${retry}'`)
    expect(onboarding).toContain(`agreementsChanged: '${changed}'`)
  })
})
