// @vitest-environment node
import { readFile } from 'node:fs/promises'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { beforeAll, describe, expect, it } from 'vitest'

// Two things of the look that no other test would miss. Nuxt UI draws the focus of a keyboard as an outline at a
// quarter of the color of the control, about 1.5:1 against the page; main.css sets the accent at full strength for
// every control. And the theme's overrides of vite.config.ts are classes that only a rule of Tailwind makes real.
// Without either the app still works, and a keyboard user loses sight of where they are, or a button its hover.
const root = fileURLToPath(new URL('../../..', import.meta.url))

describe('main.css', () => {
  let css: string

  beforeAll(async () => {
    css = await readFile(path.join(root, 'app/assets/css/main.css'), 'utf8')
  })

  it('gives the focus ring the accent color, in a rule outside the layers of Tailwind', () => {
    // At the start of a line: not nested in a layer, where it would lose to the utility that sets the faint color.
    expect(css).toMatch(/^:focus-visible \{\r?\n {2}outline-color: var\(--ui-primary\);\r?\n\}/m)
    expect(css).not.toMatch(/@layer\b/)
  })

  it('gives the ring of the header links the same color: they draw it on a pseudo-element', () => {
    // The navigation menu of Nuxt UI outlines the `::before` of a link, which the rule of the element does not reach.
    expect(css).toMatch(/^:focus-visible::before \{\r?\n {2}outline-color: var\(--ui-primary\);\r?\n\}/m)
  })

  it('names every class of the theme overrides of vite.config.ts for Tailwind', async () => {
    const config = await readFile(path.join(root, 'vite.config.ts'), 'utf8')
    const overrides = /button: \{\s*compoundVariants: \[([^]*?)\],\s*\},/.exec(config)?.[1] ?? ''
    const classes = [...overrides.matchAll(/class: '([^']+)'/g)].flatMap((match) => match[1]!.split(' '))
    const named = /^@source inline\('([^']+)'\);/m.exec(css)?.[1]?.split(' ') ?? []

    expect(classes).toEqual([
      'hover:bg-primary/85',
      'active:bg-primary/85',
      'focus-visible:outline-2',
      'focus-visible:outline-offset-2',
    ])
    expect(named.toSorted()).toEqual(classes.toSorted())
  })
})
