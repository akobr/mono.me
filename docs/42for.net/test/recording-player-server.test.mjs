// The local helper of the recording player (tools/recording-player-server.mjs): its logic, without a server or Testiny.
import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { caseIdOf, everyPage, isLocalHost, RawHeaders, setsOf, withLocalConnect } from '../tools/recording-player-server.mjs'

describe('the recording player helper', () => {
  it('groups a case\'s blobs into sets, newest first, and leaves out other files', () => {
    const sets = setsOf([
      { id: 471, blob_id: 'b471', filename: 'case-2-20261203-5ecc948.webm', title: 'Recording 2026-12-03 5ecc948 · video' },
      { id: 467, blob_id: 'b467', filename: 'case-2-20261203-5ecc948.vtt', title: 'Recording 2026-12-03 5ecc948 · captions (WebVTT)' },
      { id: 46, blob_id: 'b46', filename: 'case-2-20261203-6eeca7d.webm', title: 'Recording 2026-12-03 6eeca7d · video' },
      { id: 35, blob_id: 'b35', filename: 'notes.txt' },
      { id: 36, filename: 'case-2-20261203-aaaaaaa.webm' },
    ])

    assert.deepEqual(sets.map(set => [set.base, set.date, set.commit, set.title, set.files.map(file => file.name)]), [
      ['case-2-20261203-5ecc948', '2026-12-03', '5ecc948', 'Recording 2026-12-03 5ecc948', ['case-2-20261203-5ecc948.vtt', 'case-2-20261203-5ecc948.webm']],
      ['case-2-20261203-6eeca7d', '2026-12-03', '6eeca7d', 'Recording 2026-12-03 6eeca7d', ['case-2-20261203-6eeca7d.webm']],
    ])
    assert.deepEqual(sets[0].files[1], { id: 471, blobId: 'b471', name: 'case-2-20261203-5ecc948.webm' })
  })

  it('answers only to localhost on its port', () => {
    assert.equal(isLocalHost('localhost:4180', 4180), true)
    assert.equal(isLocalHost('127.0.0.1:4180', 4180), true)
    assert.equal(isLocalHost('evil.example:4180', 4180), false)
    assert.equal(isLocalHost('localhost:4181', 4180), false)
    assert.equal(isLocalHost(undefined, 4180), false)
  })

  it('lets the page it serves connect to itself only', () => {
    const csp = "default-src 'none'; connect-src 'none'; media-src blob:"
    assert.equal(withLocalConnect(csp), "default-src 'none'; connect-src 'self'; media-src blob:")
  })

  it('serves a blob of Testiny as an inert download, whatever its name', () => {
    assert.equal(RawHeaders['Content-Type'], 'application/octet-stream')
    assert.equal(RawHeaders['Content-Disposition'], 'attachment')
    assert.match(RawHeaders['Content-Security-Policy'], /^sandbox;/)
    assert.equal(RawHeaders['X-Content-Type-Options'], 'nosniff')
  })

  it('reads every page of a find, until a page comes back short', async () => {
    const asked = []
    const items = await everyPage(async (offset, limit) => {
      asked.push(offset)
      return Array.from({ length: offset < 4 ? limit : 1 }, (_, index) => offset + index)
    }, 2)
    assert.deepEqual(asked, [0, 2, 4])
    assert.deepEqual(items, [0, 1, 2, 3, 4])
  })

  it('reads a case id from a query, or none from a text', () => {
    assert.equal(caseIdOf('181'), 181)
    assert.equal(caseIdOf('TC-181'), 181)
    assert.equal(caseIdOf(' tc 7 '), 7)
    assert.equal(caseIdOf('bulk create'), null)
    assert.equal(caseIdOf(''), null)
  })
})
