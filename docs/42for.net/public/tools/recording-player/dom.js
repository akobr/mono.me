// The page's small DOM helpers. Nothing here touches the document at import.

export const byId = id => document.getElementById(id)

// An element with its properties (class, on<event> listeners, attributes; null and false are left out) and its children,
// nodes or text: a value of a recording goes in as text only.
export function element(tag, props = {}, ...children) {
  const node = document.createElement(tag)
  for (const [key, value] of Object.entries(props)) {
    if (value == null || value === false) {
      continue
    }

    if (key === 'class') {
      node.className = value
    } else if (key.startsWith('on')) {
      node.addEventListener(key.slice(2), value)
    } else {
      node.setAttribute(key, value === true ? '' : String(value))
    }
  }

  for (const child of children.flat()) {
    if (child != null && child !== false) {
      node.append(child instanceof Node ? child : document.createTextNode(String(child)))
    }
  }

  return node
}

// A link that opens in a new tab, or its text alone without a url.
export function link(item, className) {
  return item.url
    ? element('a', { class: className, href: item.url, target: '_blank', rel: 'noopener noreferrer' }, item.label)
    : element('span', { class: className }, item.label)
}

// Scrolls the item into the view of its scrolling box, never the page. An item that a filter hides has no place in it.
export function reveal(box, item) {
  if (item.offsetHeight === 0 || box.scrollHeight <= box.clientHeight + 1) {
    return
  }

  const top = item.offsetTop
  const bottom = top + item.offsetHeight
  if (top < box.scrollTop || bottom > box.scrollTop + box.clientHeight) {
    const still = globalThis.matchMedia?.('(prefers-reduced-motion: reduce)').matches
    box.scrollTo({ top: Math.max(0, top - 8), behavior: still ? 'auto' : 'smooth' })
  }
}

// Whether the key belongs to the element that has the focus: a text field and a select keep every key, and a control
// keeps the Space that works it, which a slider does not know.
export function keepsKey(target, key) {
  if (target?.closest?.('select, textarea, input:not([type="checkbox"], [type="radio"], [type="range"]), [contenteditable]')) {
    return true
  }

  return key === ' ' && Boolean(target?.closest?.('button, a, summary, input:not([type="range"]), video'))
}
