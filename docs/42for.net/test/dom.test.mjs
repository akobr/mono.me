// The page's DOM helpers that need no document.
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { reveal } from '../public/tools/recording-player/dom.js'

test('an item is scrolled into its box, and one that a filter hides leaves the box where it is', () => {
  const scrolled = []
  const box = { scrollHeight: 500, clientHeight: 200, scrollTop: 150, scrollTo: ({ top }) => scrolled.push(top) }
  reveal(box, { offsetTop: 400, offsetHeight: 30 })
  reveal(box, { offsetTop: 200, offsetHeight: 30 })
  reveal(box, { offsetTop: 0, offsetHeight: 0 })
  assert.deepEqual(scrolled, [392])
})
