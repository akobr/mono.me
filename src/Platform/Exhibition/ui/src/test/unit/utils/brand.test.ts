import { describe, expect, it } from 'vitest'
import {
  brandChipStyle,
  brandFill,
  brandNeutralClass,
  contrastRatio,
  isBrandColor,
  relativeLuminance,
} from '@/utils/brand'

// The brand color of a Company (spec 5.5): checked again, and only ever a fill with black or white text on it.

const hex = (red: number, green: number, blue: number) =>
  `#${[red, green, blue].map((channel) => channel.toString(16).padStart(2, '0')).join('')}`

describe('a brand color', () => {
  it('is #RRGGBB and nothing else', () => {
    expect(isBrandColor('#E8412C')).toBe(true)
    expect(isBrandColor('#0e8a7d')).toBe(true)

    for (const value of [
      '#E8412',
      '#E8412CC',
      '#FFF',
      'E8412C',
      'red',
      'rgb(232, 65, 44)',
      '#E8412G',
      ' #E8412C',
      '#E8412C;background:url(https://evil.example)',
      'var(--ui-primary)',
      '',
      null,
      undefined,
      0xe8412c,
      ['#E8412C'],
    ]) {
      expect(isBrandColor(value), String(value)).toBe(false)
    }
  })
})

describe('the contrast of two colors', () => {
  it('follows WCAG 2.1', () => {
    expect(relativeLuminance('#000000')).toBe(0)
    expect(relativeLuminance('#ffffff')).toBeCloseTo(1, 10)
    expect(contrastRatio('#000000', '#ffffff')).toBeCloseTo(21, 10)
    expect(contrastRatio('#ffffff', '#000000')).toBeCloseTo(21, 10)
    expect(contrastRatio('#777777', '#777777')).toBe(1)
    // The gray that WebAIM names as the lightest text on white that passes AA.
    expect(contrastRatio('#767676', '#ffffff')).toBeGreaterThanOrEqual(4.5)
    expect(contrastRatio('#777777', '#ffffff')).toBeLessThan(4.5)
  })
})

describe('the fill of a brand color', () => {
  it('takes the colors of the exhibition with the text that contrasts more', () => {
    // Acme's scorch-mark red and the teal of rebrand-acme read better with black, Globex purple with white.
    expect(brandFill('#E8412C')).toEqual({
      neutral: false,
      background: '#e8412c',
      text: '#000000',
      style: { backgroundColor: '#e8412c', color: '#000000' },
    })
    expect(brandFill('#0E8A7D').text).toBe('#000000')
    expect(brandFill('#7A2BD1').text).toBe('#ffffff')
    expect(brandFill('#000000').text).toBe('#ffffff')
    expect(brandFill('#FFFFFF').text).toBe('#000000')
  })

  it('has a contrast of at least 4.5:1 on any fill', () => {
    let lowest = 21

    // Every 5th step of each channel with both ends: 52³ fills, around 140,000.
    const steps = [...Array.from({ length: 52 }, (_, index) => index * 5), 255]
    for (const red of steps) {
      for (const green of steps) {
        for (const blue of steps) {
          const fill = brandFill(hex(red, green, blue))
          lowest = Math.min(lowest, contrastRatio(fill.background!, fill.text!))
        }
      }
    }

    expect(lowest).toBeGreaterThanOrEqual(4.5)
    // The worst fill is the one where black and white contrast alike: about 4.58:1.
    expect(lowest).toBeLessThan(4.7)
  })

  it('is the better of the two texts on every gray', () => {
    for (let level = 0; level <= 255; level++) {
      const fill = brandFill(hex(level, level, level))
      const other = fill.text === '#000000' ? '#ffffff' : '#000000'
      expect(contrastRatio(fill.background!, fill.text!)).toBeGreaterThanOrEqual(contrastRatio(fill.background!, other))
    }
  })

  it('is neutral for anything that is no color, and never passes the value on', () => {
    for (const value of [undefined, null, '', 'red', '#12', 'url(https://evil.example)', 42]) {
      const fill = brandFill(value)
      expect(fill).toEqual({ neutral: true })
      expect(fill.style).toBeUndefined()
      expect(brandChipStyle(fill)).toBeUndefined()
    }
    expect(brandNeutralClass).toBe('bg-accented text-highlighted')
  })

  it('gives a chip on the fill the two colors turned around: 21:1 on any brand', () => {
    expect(brandChipStyle(brandFill('#E8412C'))).toEqual({ backgroundColor: '#000000', color: '#ffffff' })
    expect(brandChipStyle(brandFill('#7A2BD1'))).toEqual({ backgroundColor: '#ffffff', color: '#000000' })
  })
})
