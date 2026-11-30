// The example of the home page: a small copy of the platform's merge (objects merge, scalars override, lists are joined),
// in the order responsibility, subject, usage, context, execution. No requests, no storage.
const layersOf = ['rst', 'sbt', 'usg', 'cnt', 'exe']
const names = { rst: 'the module', sbt: 'the customer', usg: 'the subscription', cnt: 'the environment', exe: 'this one setup' }
const module_ = { currency: 'EUR', retries: 3, features: ['vat'] }
const customers = {
  northwind: {
    title: 'Northwind', sbt: { residency: 'EU', support: '24/7' }, usg: { plan: 'enterprise', seats: 250, features: ['e-invoice'] },
    cnt: { production: { logLevel: 'Warning' }, sandbox: { logLevel: 'Debug' } }, exe: { production: { retries: 5 }, sandbox: {} },
  },
  contoso: { title: 'Contoso', sbt: { residency: 'EU', support: 'office hours' }, usg: { plan: 'standard', seats: 40 }, cnt: { production: { logLevel: 'Warning' } }, exe: { production: {} } },
}
const fabrikam = { title: 'Fabrikam', sbt: { residency: 'CH', support: 'office hours' }, usg: { plan: 'standard', seats: 15 }, cnt: { production: { logLevel: 'Information' } }, exe: { production: {} } }
const state = { customer: 'northwind', environment: 'production', changes: 0, selected: 'retries' }
let before = {}

const $ = (id) => document.getElementById(id)
function el(tag, cls, text) { const e = document.createElement(tag); if (cls) e.className = cls; if (text !== undefined) e.textContent = text; return e }

// A key may break after its dots.
function keyText(host, key) { key.split('.').forEach((part, i) => { if (i) host.append('.', document.createElement('wbr')); host.append(part) }); return host }

function current() {
  const c = customers[state.customer], env = state.environment
  return {
    rst: { key: 'rst.invoicing', doc: module_ }, sbt: { key: `sbt.${state.customer}`, doc: c.sbt }, usg: { key: `usg.${state.customer}.invoicing`, doc: c.usg },
    cnt: { key: `cnt.${state.customer}.${env}`, doc: c.cnt[env] }, exe: { key: `exe.${state.customer}.invoicing.${env}`, doc: c.exe[env] },
  }
}

function merge(layers) {
  const out = new Map()
  for (const type of layersOf) {
    for (const [name, value] of Object.entries(layers[type].doc)) {
      if (Array.isArray(value)) {
        const items = out.get(name)?.items ?? []
        for (const v of value) if (!items.some((i) => i.value === v)) items.push({ value: v, type })
        out.set(name, { items, type: out.get(name)?.type ?? type })
      } else out.set(name, { value, type, over: out.has(name) ? out.get(name) : undefined })
    }
  }
  return out
}

function segments(host, options, active, pick) {
  host.replaceChildren(...options.map(([id, title, disabled, cls]) => {
    const b = el("button", cls, title); b.type = 'button'; b.disabled = !!disabled
    if (!cls) b.setAttribute('aria-pressed', String(id === active))
    b.onclick = () => pick(id); return b
  }))
}

function change(mutate) { mutate(); state.changes++; render() }

function render() {
  const c = customers[state.customer]
  if (!c.cnt[state.environment]) state.environment = 'production'
  const layers = current(), result = merge(layers)

  $('demo-who').textContent = `${c.title} in ${state.environment}`
  $('demo-changes').textContent = state.changes === 1 ? '1 change' : `${state.changes} changes`
  const list = Object.entries(customers).map(([id, x]) => [id, x.title])
  if (!customers.fabrikam) list.push(['+', '+ New customer: Fabrikam', false, 'add'])
  segments($('customers'), list, state.customer, (id) => {
    if (id === '+') change(() => { customers.fabrikam = fabrikam; state.customer = 'fabrikam'; state.environment = 'production' })
    else { state.customer = id; render() }
    focusPressed('customers')
  })
  segments($('environments'), [['production', 'production'], ['sandbox', 'sandbox', !c.cnt.sandbox]], state.environment, (id) => { state.environment = id; render(); focusPressed('environments') })

  $('layers').replaceChildren(...layersOf.map((type) => {
    const li = el('li', type), key = keyText(el('span', 'key'), layers[type].key), val = el('span', 'val')
    li.dataset.type = type
    key.append(el('span', 'name', names[type][0].toUpperCase() + names[type].slice(1)))
    const entries = Object.entries(layers[type].doc)
    if (!entries.length) val.append(el('span', 'none', 'nothing of its own'))
    entries.forEach(([n, v]) => val.append(el('span', 'prop', `${n}: ${JSON.stringify(v)}`)))
    if (type === 'exe') {
      const step = el('span', 'step', 'retries')
      for (const [sign, d] of [['−', -1], ['+', 1]]) {
        const b = el('button', '', sign); b.type = 'button'; b.setAttribute('aria-label', d > 0 ? 'More retries for this setup' : 'Fewer retries for this setup'); b.dataset.d = d
        // The value stays between 0 and 9: a button at its end is disabled, so a click is always a change.
        const now = result.get('retries').value, next = now + d
        b.disabled = next < 0 || next > 9
        b.onclick = () => {
          change(() => { layers.exe.doc.retries = next; state.selected = 'retries' })
          const same = document.querySelector(`.step [data-d="${d}"]`)
          ;(same.disabled ? document.querySelector(`.step [data-d="${-d}"]`) : same).focus()
        }
        step.append(b)
      }
      val.append(step)
    }
    li.append(key, val); return li
  }))

  const doc = $('doc'); doc.replaceChildren(el('div', 'brace', '{'))
  const now = {}
  function line(id, text, value, type, cls = '') {
    const b = el('button', `${type} ${cls}`); b.type = 'button'; b.dataset.id = id
    if (text) b.append(el('span', 'p', text), ': ')
    b.append(el('span', 'v', value)); b.onclick = () => { state.selected = id; mark(result, layers) }; b.onmouseenter = b.onfocus = b.onclick
    now[id] = value; if (before[id] !== undefined ? before[id] !== value : Object.keys(before).length) b.classList.add('fresh')
    doc.append(b)
  }
  for (const [n, r] of result) {
    if (r.items) { line(n, n, '[', r.type); r.items.forEach((i) => line(`${n}/${i.value}`, '', JSON.stringify(i.value), i.type, 'item')); doc.append(el('div', 'brace close', ']')) } else line(n, n, JSON.stringify(r.value), r.type)
  }
  doc.append(el('div', 'brace', '}')); before = now
  if (!(state.selected in now)) state.selected = 'retries'
  mark(result, layers)
}

function focusPressed(id) { $(id).querySelector('[aria-pressed="true"]')?.focus() }

function mark(result, layers) {
  const [n, item] = state.selected.split('/'), r = result.get(n), type = item ? r.items.find((i) => i.value === item).type : r.type
  document.querySelectorAll('#doc button').forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.id === state.selected)))
  document.querySelectorAll('#layers li').forEach((li) => li.classList.toggle('on', li.dataset.type === type))
  const why = $('why'); why.className = `why ${type}`; const code = keyText(el('code'), layers[type].key)
  why.replaceChildren(item ? `"${item}" was added by ` : `${n} was set by `, code, ` (${names[type]})`, r.over && !item ? `, instead of ${JSON.stringify(r.over.value)} from ${layers[r.over.type].key}.` : '.')
}
render()

// Code tabs (arrow keys move, as tabs do).
const tabs = [...document.querySelectorAll('[role=tab]')]
function openTab(tab, focus) { tabs.forEach((t) => { const on = t === tab; t.setAttribute('aria-selected', String(on)); t.tabIndex = on ? 0 : -1; $(t.getAttribute('aria-controls')).hidden = !on }); if (focus) tab.focus() }
// The panels are all visible without JavaScript; the script shows only the selected one.
openTab(tabs.find((t) => t.getAttribute('aria-selected') === 'true') ?? tabs[0])
tabs.forEach((t, i) => { t.onclick = () => openTab(t); t.onkeydown = (e) => { const d = { ArrowRight: 1, ArrowLeft: -1 }[e.key]; if (d) { e.preventDefault(); openTab(tabs[(i + d + tabs.length) % tabs.length], true) } } })

// The graph of the example.
const nodes = {
  'sbt.northwind': [90, 120, 'sbt'], 'sbt.contoso': [90, 310, 'sbt'], 'cnt.northwind.production': [300, 40, 'cnt'],
  'usg.northwind.invoicing': [330, 150, 'usg'], 'usg.northwind.portal': [330, 230, 'usg'], 'usg.contoso.invoicing': [330, 340, 'usg'],
  'exe.northwind.invoicing.production': [610, 60, 'exe'], 'exe.northwind.portal.production': [610, 130, 'exe'], 'rst.invoicing': [700, 230, 'rst'], 'rst.portal': [700, 340, 'rst'],
}
const edges = [['sbt.northwind', 'cnt.northwind.production'], ['sbt.northwind', 'usg.northwind.invoicing'], ['sbt.northwind', 'usg.northwind.portal'], ['sbt.contoso', 'usg.contoso.invoicing'], ['rst.invoicing', 'usg.northwind.invoicing'], ['rst.invoicing', 'usg.contoso.invoicing'], ['rst.portal', 'usg.northwind.portal'], ['usg.northwind.invoicing', 'exe.northwind.invoicing.production'], ['cnt.northwind.production', 'exe.northwind.invoicing.production'], ['usg.northwind.portal', 'exe.northwind.portal.production'], ['cnt.northwind.production', 'exe.northwind.portal.production']]
const asks = {
  northwind: [['sbt.northwind', 'usg.northwind.invoicing', 'usg.northwind.portal', 'rst.invoicing', 'rst.portal'], 'Invoicing on the enterprise plan, and the portal.'],
  invoicing: [['rst.invoicing', 'usg.northwind.invoicing', 'usg.contoso.invoicing', 'sbt.northwind', 'sbt.contoso'], 'Northwind on the enterprise plan, and Contoso on the standard plan.'],
  production: [['cnt.northwind.production', 'exe.northwind.invoicing.production', 'exe.northwind.portal.production'], 'Two setups: invoicing and the portal.'],
}
const svg = $('graph'), ns = 'http://www.w3.org/2000/svg'
const s = (tag, attrs) => { const e = document.createElementNS(ns, tag); for (const k in attrs) e.setAttribute(k, attrs[k]); return e }
for (const [a, b] of edges) { const l = s('line', { x1: nodes[a][0], y1: nodes[a][1], x2: nodes[b][0], y2: nodes[b][1] }); l.dataset.a = a; l.dataset.b = b; svg.append(l) }
for (const [key, [x, y, type]] of Object.entries(nodes)) { const g = s('g', { class: type }); g.dataset.key = key; g.append(s('circle', { cx: x, cy: y, r: 9 })); const t = s('text', { x, y: type === 'rst' || key === 'usg.northwind.portal' ? y + 28 : y - 18, 'text-anchor': 'middle' }); t.textContent = key; g.append(t); svg.append(g) }
function ask(id) {
  const [keys, answer] = asks[id]
  document.querySelectorAll('[data-ask]').forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.ask === id)))
  svg.querySelectorAll('g').forEach((g) => g.classList.toggle('off', !keys.includes(g.dataset.key)))
  svg.querySelectorAll('line').forEach((l) => { const on = keys.includes(l.dataset.a) && keys.includes(l.dataset.b); l.classList.toggle('on', on); l.classList.toggle('off', !on) })
  $('graph-answer').textContent = answer
}
document.querySelectorAll('[data-ask]').forEach((b) => { b.onclick = () => ask(b.dataset.ask) })
ask('northwind')
