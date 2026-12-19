// The local helper of the recording player (tools/recording-player-server.mjs): its logic, without a server or Testiny.
import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { caseIdOf, everyPage, isLocalHost, projectsOf, RawHeaders, setsOf, TestinyError, withLocalConnect } from '../tools/recording-player-server.mjs'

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

  it('lists the projects a key may read, one by one when it may not read them all', async () => {
    const all = [{ id: 1, key: '2SP', name: 'Platform' }]
    assert.deepEqual(await projectsOf(async () => all, async () => assert.fail('no read')), all)

    const denied = id => new TestinyError(403, 'API_ACCESS_DENIED', 'GET', `project/${id}`)
    const missing = id => new TestinyError(404, 'API_DATA_NOT_FOUND', 'GET', `project/${id}`)
    const read = []
    const projects = await projectsOf(
      async () => {
        throw denied('find')
      },
      async id => {
        read.push(id)
        if (id === 1 || id === 3) {
          return { id, key: `P${id}`, name: `Project ${id}` }
        }

        throw id === 2 ? denied(id) : missing(id)
      },
      { batch: 3 })
    assert.deepEqual(projects.map(project => project.id), [1, 3])
    assert.deepEqual(read, [1, 2, 3, 4, 5, 6])
  })

  it('passes on any other error of Testiny', async () => {
    await assert.rejects(projectsOf(async () => {
      throw new TestinyError(401, 'API_UNAUTHORIZED', 'POST', 'project/find')
    }, async () => null), /401/)
    await assert.rejects(projectsOf(async () => {
      throw new TestinyError(403, 'API_ACCESS_DENIED', 'POST', 'project/find')
    }, async () => {
      throw new TestinyError(500, null, 'GET', 'project/1')
    }), /500/)
  })
})
