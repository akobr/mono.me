/**
 * The brand color of a Company (spec 5.5). It comes from the platform through a backend, so it is checked again
 * here, and it is only ever a fill: a band or a badge, with black or white text on it, whichever contrasts more.
 * It is never a text or a border color: a brand may be any color, and only a fill can promise its contrast.
 */

const brandColor = /^#[0-9a-f]{6}$/i

/** `#RRGGBB` and nothing else: the value goes into a style. */
export const isBrandColor = (value: unknown): value is string => typeof value === 'string' && brandColor.test(value)

const black = '#000000'
const white = '#ffffff'

/** The relative luminance of a `#RRGGBB` color (WCAG 2.1). */
export function relativeLuminance(color: string): number {
  const channel = (offset: number) => {
    const value = Number.parseInt(color.slice(offset, offset + 2), 16) / 255
    return value <= 0.039_28 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4
  }

  return 0.2126 * channel(1) + 0.7152 * channel(3) + 0.0722 * channel(5)
}

/** The contrast ratio of two `#RRGGBB` colors (WCAG 2.1), from 1 to 21. */
export function contrastRatio(first: string, second: string): number {
  const [darker, lighter] = [relativeLuminance(first), relativeLuminance(second)].toSorted((a, b) => a - b) as [
    number,
    number,
  ]
  return (lighter + 0.05) / (darker + 0.05)
}

/** A fill in a brand color with the text that reads on it; `neutral` when the value is no color. */
export type BrandFill =
  | {
      neutral: false
      background: string
      text: typeof black | typeof white
      style: { backgroundColor: string; color: string }
    }
  | { neutral: true; background?: undefined; text?: undefined; style?: undefined }

/**
 * The fill for a brand color. Black or white text, whichever contrasts more: the better of the two is at least
 * 4.58:1 on any color, so the text is always AA. Anything that is not `#RRGGBB` gives the neutral fill, which the
 * component draws with the theme's own colors (`brandNeutralClass`).
 */
export function brandFill(color: unknown): BrandFill {
  if (!isBrandColor(color)) {
    return { neutral: true }
  }

  const background = color.toLowerCase()
  const text = contrastRatio(background, black) >= contrastRatio(background, white) ? black : white
  return { neutral: false, background, text, style: { backgroundColor: background, color: text } }
}

/** The classes of the neutral fill, for a tenant without a color. */
export const brandNeutralClass = 'bg-accented text-highlighted'

/**
 * A chip that sits on a brand fill: the fill's text color as its background, and the opposite as its text. Black on
 * white or white on black, so it reads on any brand.
 */
export function brandChipStyle(fill: BrandFill): { backgroundColor: string; color: string } | undefined {
  return fill.neutral ? undefined : { backgroundColor: fill.text, color: fill.text === black ? white : black }
}
