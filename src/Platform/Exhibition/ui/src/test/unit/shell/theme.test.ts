import { defineComponent, h } from 'vue'
import { describe, expect, it } from 'vitest'
import UButton from '@nuxt/ui/components/Button.vue'
import { mountInApp } from '../../helpers'

// Two looks of Nuxt UI are below WCAG AA and are set right once for the whole app (vite.config.ts and main.css):
// the fill of a hovered solid primary button on the dark theme, and the faint ring of the keyboard's focus. Axe
// sees neither unless a pointer rests on a button or a key was pressed, so the overrides are pinned here; the rule
// of main.css is pinned in test/unit/build/focus-ring.test.ts.

/** A page with one button of Nuxt UI, as any page of the app writes it. */
const page = (props: Record<string, unknown>) =>
  defineComponent({ render: () => h(UButton, { label: 'Start', ...props }) })

describe('the theme', () => {
  it('keeps most of the fill of a solid primary button under the pointer, so its label stays readable', async () => {
    const { host } = await mountInApp(page({}))

    const classes = host.find('button').classes()
    expect(classes).toContain('bg-primary')
    expect(classes).toContain('hover:bg-primary/85')
    expect(classes).toContain('active:bg-primary/85')
    // The value of Nuxt UI: 4.1:1 on the dark theme.
    expect(classes).not.toContain('hover:bg-primary/75')
    expect(classes).not.toContain('active:bg-primary/75')
  })

  it('leaves a gap between a filled button and its focus ring, which has the color of the fill', async () => {
    for (const color of ['primary', 'neutral']) {
      const { host } = await mountInApp(page({ color }))

      const classes = host.find('button').classes()
      expect(classes).toContain('focus-visible:outline-2')
      expect(classes).toContain('focus-visible:outline-offset-2')
    }
  })

  it('leaves the other buttons as Nuxt UI draws them', async () => {
    const { host } = await mountInApp(page({ color: 'neutral', variant: 'outline' }))

    const classes = host.find('button').classes()
    expect(classes).toContain('focus-visible:outline-3')
    expect(classes).not.toContain('focus-visible:outline-offset-2')
  })
})
