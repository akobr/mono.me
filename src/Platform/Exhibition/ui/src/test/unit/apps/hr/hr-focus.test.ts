import { afterEach, describe, expect, it } from 'vitest'
import { keepingFocus } from '@/components/apps/hr/hr-focus'

// A button of the HR page is held while its action is on its way, and a browser takes the focus from a held button.
// The page gives it back, so a keyboard stays where it was. Here the browser's part is played by hand: the test
// holds the button and takes the focus, as Chrome does.

function button(label: string): HTMLButtonElement {
  const element = document.createElement('button')
  element.textContent = label
  document.body.append(element)
  return element
}

/** What a browser does to a focused button that becomes disabled. */
function hold(element: HTMLButtonElement): void {
  element.blur()
  element.disabled = true
}

afterEach(() => {
  document.body.replaceChildren()
})

describe('keeping the focus over an action', () => {
  it('gives the focus back to the button that was held', async () => {
    const report = button('Report an incident')
    report.focus()

    const outcome = await keepingFocus(async () => {
      hold(report)
      expect(document.activeElement).not.toBe(report)
      report.disabled = false
      return 'done'
    })

    expect(outcome).toBe('done')
    expect(document.activeElement).toBe(report)
  })

  it('leaves the focus where the visitor moved it meanwhile', async () => {
    const report = button('Report an incident')
    const other = button('Request leave')
    report.focus()

    await keepingFocus(async () => {
      hold(report)
      report.disabled = false
      other.focus()
    })

    expect(document.activeElement).toBe(other)
  })

  it('does nothing for a button that is gone, or still held', async () => {
    const gone = button('Report an incident')
    gone.focus()
    await keepingFocus(async () => {
      hold(gone)
      gone.remove()
    })
    expect(document.activeElement).not.toBe(gone)

    const held = button('Report an incident')
    held.focus()
    await keepingFocus(async () => hold(held))
    expect(document.activeElement).not.toBe(held)
  })

  it('does nothing when nothing had the focus', async () => {
    const report = button('Report an incident')

    await keepingFocus(async () => undefined)

    expect(document.activeElement).not.toBe(report)
  })

  it('gives the focus back when the action throws, and lets the error through', async () => {
    const report = button('Report an incident')
    report.focus()

    await expect(
      keepingFocus(async () => {
        hold(report)
        report.disabled = false
        throw new Error('no answer')
      }),
    ).rejects.toThrow('no answer')

    expect(document.activeElement).toBe(report)
  })
})
