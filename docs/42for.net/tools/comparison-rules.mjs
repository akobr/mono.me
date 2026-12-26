// Writes public/tools/recording-player/comparison-rules.js from the shared rules of comparing recordings,
// src/Libraries/Testing/conformance/rules.json: node tools/comparison-rules.mjs. Run it after a change of the rules;
// test/comparison-conformance.test.mjs fails while the two differ.
import { readFileSync, writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

const from = new URL('../../../src/Libraries/Testing/conformance/rules.json', import.meta.url)
const to = new URL('../public/tools/recording-player/comparison-rules.js', import.meta.url)
const { $schema, description, ...rules } = JSON.parse(readFileSync(from, 'utf8'))

// The value as JavaScript in the style of the page: single quotes, an object on one line while it is short.
const quote = text => `'${text.replace(/\\/g, '\\\\').replace(/'/g, "\\'")}'`
const print = (value, indent) => {
  const inner = `${indent}  `
  if (typeof value === 'string') return quote(value)
  if (typeof value !== 'object') return String(value)
  if (Array.isArray(value)) return value.every(item => typeof item === 'string') ? `[${value.map(quote).join(', ')}]` : `[\n${value.map(item => `${inner}${print(item, inner)},\n`).join('')}${indent}]`
  const entries = Object.entries(value)
  const line = `{ ${entries.map(([name, item]) => `${name}: ${print(item, inner)}`).join(', ')} }`
  return entries.every(([, item]) => typeof item !== 'object') && (line.length < 140 || 'pattern' in value) ? line : `{\n${entries.map(([name, item]) => `${inner}${name}: ${print(item, inner)},\n`).join('')}${indent}}`
}
writeFileSync(to, `// The shared rules of comparing two recordings, a copy of src/Libraries/Testing/conformance/rules.json, because the page's
// Content Security Policy allows no request for a file. Written by tools/comparison-rules.mjs; do not edit it.
export const Rules = ${print(rules, '')}
`)
console.log(`Written: ${fileURLToPath(to)}`)
