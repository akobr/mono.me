// The page's small DOM helpers, shared by the player (player.js) and the comparison (compare.js).

export const byId = id => document.getElementById(id)

// An element with its properties (class, on<event> handlers, attributes) and children (nodes or text).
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

// A link that opens in a new tab, or plain text without a url.
export function link(item, className) {
  return item.url
    ? element('a', { class: className, href: item.url, target: '_blank', rel: 'noopener noreferrer' }, item.label)
    : element('span', { class: className }, item.label)
}
