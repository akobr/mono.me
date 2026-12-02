import { describe, expect, it } from 'vitest'
import type { SimulationResult } from '@/components/apps/cad/cad-schemas'
import {
  cadTexts,
  drawingHeights,
  drawnLine,
  forecastOf,
  gearIcon,
  gravityNote,
  gravityText,
  listOf,
  lookOf,
  outcomeOf,
  partInfo,
  stockOf,
} from '@/components/apps/cad/cad-texts'
import cadTenants from '@/mock/fixtures/cad.tenants.json'

// What LooneyCAD's page says and knows by itself: the friendly names of the parts, the sentences it makes of the
// settings, and the small rules behind its cards.

const settings = cadTenants.tenants[0]!.settings

const result = (change: Partial<SimulationResult> = {}): SimulationResult => ({
  part: 'safe',
  kind: 'safe',
  weightKg: 900,
  suspended: true,
  hangTimeMs: 3000,
  falls: false,
  drawing: { style: 'cel-shaded', outlines: true, speedLines: true },
  verdict: '',
  ...change,
})

describe('the parts the page knows', () => {
  it('has a friendly name and a drawing for every part of the tenant catalog', () => {
    expect(settings.catalogParts.map((part) => [partInfo(part).label, partInfo(part).drawing])).toEqual([
      ['One-ton anvil', 'anvil'],
      ['Ten-ton anvil', 'anvil'],
      ['Grand piano', 'piano'],
      ['Safe', 'safe'],
      ['Dehydrated boulder', 'boulder'],
      ['Hundred-ton anvil', 'anvil'],
    ])
  })

  it('draws the three anvils in three sizes, with their weight painted on', () => {
    const anvils = ['anvil-1t', 'anvil-10t', 'anvil-100t'].map((part) => partInfo(part))

    expect(anvils.map((anvil) => anvil.mark)).toEqual(['1 T', '10 T', '100 T'])
    expect(anvils[0]!.scale).toBeLessThan(anvils[1]!.scale)
    expect(anvils[1]!.scale).toBeLessThan(anvils[2]!.scale)
  })

  it('keeps the name of a part it does not know, and draws a crate', () => {
    expect(partInfo('rubber-chicken')).toEqual({ label: 'rubber-chicken', drawing: 'crate', scale: 1 })
    // A name that every object has is still a part of a catalog, not a member of the table.
    expect(partInfo('constructor').drawing).toBe('crate')
    expect(partInfo('toString').label).toBe('toString')
  })

  it('knows how tall every drawing is', () => {
    for (const part of [...settings.catalogParts, 'rubber-chicken']) {
      expect(drawingHeights[partInfo(part).drawing]).toBeGreaterThan(0)
    }
  })
})

describe('the look of the scene', () => {
  it('is cel-shaded with outlines and speed lines for the tenant of the exhibition', () => {
    expect(lookOf(settings.rendering)).toEqual({ style: 'cel-shaded', cel: true, outlines: true, speedLines: true })
    expect(drawnLine(lookOf(settings.rendering))).toBe('cel-shaded, with outlines, with speed lines')
  })

  it('draws nothing that the configuration does not say', () => {
    expect(lookOf(undefined)).toEqual({ style: undefined, cel: false, outlines: false, speedLines: false })
    expect(lookOf({})).toMatchObject({ cel: false, outlines: false, speedLines: false })
    expect(drawnLine(lookOf(undefined))).toBe(
      'plain (the tenant names no style), without outlines, without speed lines',
    )
  })

  it('draws another style plain, and says which', () => {
    const look = lookOf({ style: 'wireframe', outlines: true, speedLines: false })

    expect(look.cel).toBe(false)
    expect(drawnLine(look)).toBe(
      'plain (this page draws only cel-shaded, and the style is "wireframe"), with outlines, without speed lines',
    )
  })
})

describe('a list in a sentence', () => {
  it('joins with commas and one word before the last', () => {
    expect(listOf([])).toBe('')
    expect(listOf(['anvil'])).toBe('anvil')
    expect(listOf(['anvil', 'piano'])).toBe('anvil or piano')
    expect(listOf(['anvil', 'piano', 'safe', 'boulder'])).toBe('anvil, piano, safe or boulder')
    expect(listOf(['helmet', 'umbrella'], 'and')).toBe('helmet and umbrella')
  })
})

describe('the outcome of a drop in a few words', () => {
  it('says how long the worker held the part, and how it ended', () => {
    expect(outcomeOf(result())).toEqual({ held: 'Held for 3 s', end: 'Drifted off' })
    expect(outcomeOf(result({ hangTimeMs: 8000, falls: true, fallMs: 2019 }))).toEqual({
      held: 'Held for 8 s',
      end: 'Fell in 2.02 s',
    })
    expect(outcomeOf(result({ suspended: false, hangTimeMs: 0 }))).toEqual({ held: 'Not held', end: 'Drifted off' })
    expect(outcomeOf(result({ falls: true }))).toMatchObject({ end: 'Fell' })
  })
})

describe('what the worker would do, from the settings alone', () => {
  it('holds the kinds of its scan from the minimum weight on, for the hang time, and then nothing pulls', () => {
    expect(forecastOf(settings)).toBe(
      'The worker holds an anvil, piano, safe or boulder of 100 kg or more for 3 s, then lets go. Then the part drifts off, because nothing pulls.',
    )
  })

  it('follows the two scenarios of the application', () => {
    const hangTime = { ...settings, job: { ...settings.job, suspend: { ...settings.job.suspend, hangTimeMs: 8000 } } }
    const gravityOn = { ...settings, simulation: { ...settings.simulation, gravity: 9.81 } }

    expect(forecastOf(hangTime)).toContain('for 8 s, then lets go. Then the part drifts off')
    expect(forecastOf(gravityOn)).toContain('for 3 s, then lets go. Then gravity takes the part.')
  })

  it('holds nothing without a worker or without kinds to scan for', () => {
    expect(forecastOf({ simulation: { gravity: 0 } })).toBe(
      'The worker holds nothing. A part drifts off at once, because nothing pulls.',
    )
    expect(forecastOf({ job: { scan: { objects: [] } }, simulation: { gravity: 9.81 } })).toBe(
      'The worker holds nothing. A part falls at once.',
    )
  })

  it('says what it can of a worker with half its settings', () => {
    expect(forecastOf({ job: { scan: { objects: ['piano'] } } })).toBe(
      'The worker holds a piano for no time at all, then lets go. Then the part drifts off, because nothing pulls.',
    )
  })
})

describe('the gravity of the simulation', () => {
  it('is written with its unit', () => {
    expect(gravityText(0)).toBe('0 m/s²')
    expect(gravityText(9.81)).toBe('9.81 m/s²')
  })

  it('pulls only above zero, as the application rules', () => {
    expect(gravityNote(9.81)).toBe('On: a part falls')
    expect(gravityNote(0.001)).toBe('On: a part falls')
    expect(gravityNote(0)).toBe('Off: a part drifts away')
    expect(gravityNote(-1)).toBe('Off: a part drifts away')
    expect(gravityNote(undefined)).toBe('Not set: a part drifts away')
  })
})

describe('the anvil stock against its reorder level', () => {
  it('is well stocked at the baseline: the bar is full and the level sits at a tenth of it', () => {
    const stock = stockOf(settings.inventory)!

    expect(stock).toMatchObject({ stock: 980, reorder: 100, max: 980, stockPercent: 100, low: false })
    expect(stock.reorderPercent).toBeCloseTo(10.2, 1)
  })

  it('is low at the reorder level and under it', () => {
    expect(stockOf({ anvilStockTons: 100, reorderAtTons: 100 })).toMatchObject({ low: true, stockPercent: 100 })
    expect(stockOf({ anvilStockTons: 50, reorderAtTons: 100 })).toMatchObject({
      low: true,
      max: 100,
      stockPercent: 50,
      reorderPercent: 100,
    })
    expect(stockOf({ anvilStockTons: 0, reorderAtTons: 0 })).toMatchObject({ low: true, max: 1, stockPercent: 0 })
  })

  it('draws no bar without both numbers, or with one that is no amount', () => {
    expect(stockOf(undefined)).toBeUndefined()
    expect(stockOf({})).toBeUndefined()
    expect(stockOf({ anvilStockTons: 980 })).toBeUndefined()
    expect(stockOf({ anvilStockTons: -1, reorderAtTons: 100 })).toBeUndefined()
    expect(stockOf({ anvilStockTons: Number.NaN, reorderAtTons: 100 })).toBeUndefined()
    expect(stockOf({ anvilStockTons: Number.POSITIVE_INFINITY, reorderAtTons: 100 })).toBeUndefined()
  })
})

describe('the safety gear', () => {
  it('has an icon for every piece of the tenant, and a shield for any other', () => {
    expect(settings.safety.mandatoryGear.map((gear) => gearIcon(gear))).toEqual([
      'i-lucide-hard-hat',
      'i-lucide-umbrella',
      'i-lucide-wind',
      'i-lucide-signpost',
    ])
    expect(gearIcon('lead boots')).toBe('i-lucide-shield-check')
    expect(gearIcon('constructor')).toBe('i-lucide-shield-check')
  })
})

describe('the texts of the page', () => {
  /** Every sentence of the page, with a sample put into the ones that take a value. */
  function sentences(value: unknown): string[] {
    if (typeof value === 'string') {
      return [value]
    }
    if (typeof value === 'function') {
      const sample = (value as (...values: unknown[]) => unknown)('3 s', '12 s', 'Drifted off')
      return typeof sample === 'string' ? [sample] : []
    }
    return typeof value === 'object' && value !== null ? Object.values(value).flatMap((entry) => sentences(entry)) : []
  }

  it('are dry: no exclamation mark, and none of the words of an advertisement', () => {
    const all = [...sentences(cadTexts), forecastOf(settings)]

    expect(all.length).toBeGreaterThan(60)
    for (const sentence of all) {
      expect(sentence).not.toContain('!')
      expect(sentence).not.toMatch(/\b(amazing|awesome|powerful|seamless|simply|just)\b/i)
    }
  })

  it('names the tenant as an inactive one by its status, in lower case', () => {
    expect(cadTexts.inactive.refuses('Disabled')).toBe(
      'LooneyCAD drops nothing for this tenant while it is disabled. With this configuration it would do this:',
    )
  })
})
