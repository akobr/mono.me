import { describe, expect, it } from 'vitest'
import { appCardList, appCards, appNames, appPath, appTexts, isAppName } from '@/utils/apps'

describe('the applications of the exhibition', () => {
  it('are cad, crm, hr and social, one per Solution', () => {
    expect(appNames).toEqual(['cad', 'crm', 'hr', 'social'])
    expect(appCardList.map((card) => card.name)).toEqual(['cad', 'crm', 'hr', 'social'])
    expect(appCardList.map((card) => card.solution)).toEqual(['CAD', 'CRM', 'HR', 'Social'])
  })

  it('carry the names of their Applications', () => {
    expect(appCards.cad.title).toBe('LooneyCAD')
    expect(appCards.crm.title).toBe('BoomDesk and LairForce CRM')
    expect(appCards.hr.title).toBe('ToonDayHR and HammockHR')
    expect(appCards.social.title).toBe('ScorpioSlack')
  })

  it('say who uses each: CAD is Acme only, Social is Globex only', () => {
    expect(appCards.cad.who).toBe('Acme Corp, in Anvil Logistics.')
    expect(appCards.cad.who).not.toContain('Globex')
    expect(appCards.crm.who).toBe('Acme Corp in Rocket Skates and Tunnel Painting, Globex in Talent Acquisition.')
    expect(appCards.hr.who).toBe('Three Departments of Acme Corp, and Talent Acquisition of Globex.')
    expect(appCards.social.who).toBe('Globex, in Doomsday Device UX and Talent Acquisition.')
    expect(appCards.social.who).not.toContain('Acme')
  })

  it('say what each is and one thing to try, in a sentence each', () => {
    for (const card of appCardList) {
      expect(card.what, card.name).toMatch(/^[A-Z].*\.$/)
      expect(card.tryIt, card.name).toMatch(/^[A-Z].*\.$/)
      expect(card.icon, card.name).toMatch(/^i-lucide-[a-z-]+$/)
    }
    expect(appCards.crm.tryIt).toBe('Open a ticket and read its number.')
  })

  it('have a page each', () => {
    expect(appNames.map(appPath)).toEqual(['/apps/cad', '/apps/crm', '/apps/hr', '/apps/social'])
    expect(appTexts.open(appCards.cad)).toBe('Open LooneyCAD')
  })

  it('know their names, and nothing else', () => {
    expect(isAppName('crm')).toBe(true)
    expect(isAppName('CRM')).toBe(false)
    expect(isAppName('director')).toBe(false)
    expect(isAppName('constructor')).toBe(false)
    expect(isAppName(['cad'])).toBe(false)
    expect(isAppName(undefined)).toBe(false)
  })
})
