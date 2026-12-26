// Tabs of the page: the arrow keys move between the tabs shown, and only the selected one is in the tab order. tab(name)
// and panel(name) give their elements.
export function createTabs(names, { tab, panel }) {
  const shown = () => names.filter(name => !tab(name).hidden)

  function select(selected) {
    for (const name of names) {
      panel(name).hidden = name !== selected
      tab(name).setAttribute('aria-selected', String(name === selected))
      tab(name).tabIndex = name === selected ? 0 : -1
    }
  }

  for (const name of names) {
    tab(name).addEventListener('click', () => select(name))
    tab(name).addEventListener('keydown', event => {
      const direction = { ArrowLeft: -1, ArrowRight: 1 }[event.key]
      if (!direction) {
        return
      }

      event.preventDefault()
      const all = shown()
      const next = all[(all.indexOf(name) + direction + all.length) % all.length]
      select(next)
      tab(next).focus()
    })
  }

  return {
    select,
    // Shows or hides a tab, such as the review of a recording without one.
    offer(name, offered) {
      tab(name).hidden = !offered
    },
  }
}
