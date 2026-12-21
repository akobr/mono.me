// The local helper of the recording player (tools/recording-player-server.mjs): its logic without Testiny, and its
// recording stores, a folder in a temporary directory and an Azure Blob container answered by a fake server on this
// machine.
import assert from 'node:assert/strict'
import { mkdir, mkdtemp, rm, utimes, writeFile } from 'node:fs/promises'
import { createServer, request as httpRequest } from 'node:http'
import { tmpdir } from 'node:os'
import { join, parse } from 'node:path'
import { after, before, describe, it } from 'node:test'
import {
  azureCliToken,
  blobStore,
  caseIdOf,
  completeSetsOf,
  containerOf,
  createHelper,
  everyPage,
  folderStore,
  isLocalHost,
  listingOf,
  prefixOf,
  RawHeaders,
  SetFile,
  setFileOf,
  setsOf,
  storeCases,
  storeFileOf,
  storeOf,
  withLocalConnect,
} from '../tools/recording-player-server.mjs'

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

describe('the names of recording sets', () => {
  it('reads a set\'s file whose case id is a reference with \'-\', from the end of its name', () => {
    assert.deepEqual(setFileOf('case-SCH-TYP-06-20261219-3a6b6db.timeline.json'), {
      base: 'case-SCH-TYP-06-20261219-3a6b6db', caseId: 'SCH-TYP-06', date: '2026-12-19', commit: '3a6b6db', variant: null, suffix: 'timeline.json',
    })
    assert.equal(SetFile.exec('case-SCH-TYP-06-20261219-3a6b6db.webm')[2], 'SCH-TYP-06')
    assert.equal(setFileOf('case-12-A-20261219-abc.chapters.vtt').caseId, '12-A')
    assert.equal(setFileOf('case-v1.2-20261219-abc.webm').caseId, 'v1.2')
  })

  it('reads a numeric id as before, and no name of another kind', () => {
    assert.deepEqual(setFileOf('case-2-20261203-5ecc948.webm'), { base: 'case-2-20261203-5ecc948', caseId: '2', date: '2026-12-03', commit: '5ecc948', variant: null, suffix: 'webm' })
    for (const name of ['notes.txt', 'case-2-x.webm', 'case--20261219-abc.webm', 'case-SCH-20261219.webm', 'case-SCH--20261219-abc.webm', 'case-SCH-TYP-06-20261219-3a6b6db', 'case-2-20260230-5ecc948.webm', 'case-2-20261301-5ecc948.webm', 'case-2-20261203-5ecc9481.webm', 'case-2-20261203-5ecc 94.webm', null]) {
      assert.equal(setFileOf(name), null, String(name))
    }
  })

  it('reads the variant after the commit, its words joined by \'-\' again', () => {
    assert.deepEqual(setFileOf('case-SCH-TYP-06-20261219-3a6b6db-two_words.timeline.json'), {
      base: 'case-SCH-TYP-06-20261219-3a6b6db-two_words', caseId: 'SCH-TYP-06', date: '2026-12-19', commit: '3a6b6db', variant: 'two-words', suffix: 'timeline.json',
    })
    assert.equal(SetFile.exec('case-491-20261219-3a6b6db-type.webm')[5], 'type')
    // A variant that looks like a day or a commit, and an id that holds a day and a commit, read from the end.
    assert.equal(setFileOf('case-491-20261219-local-20261218.webm').variant, '20261218')
    assert.equal(setFileOf('case-491-20261219-abc-def.webm').commit, 'abc')
    assert.equal(setFileOf('case-X-20261218-abc-20261219-3a6b6db.webm').caseId, 'X-20261218-abc')
    assert.equal(setFileOf('case-X-20261218-abc-20261219-3a6b6db.webm').variant, null)
    for (const name of ['case-491-20261219-3a6b6db-.webm', 'case-491-20261219-3a6b6db-two words.webm', 'case-491-20261219-3a6b6db-type']) {
      assert.equal(setFileOf(name), null, name)
    }
  })

  it('keeps the variants of a case apart, of one day and commit', () => {
    const names = ['type', 'two_words'].flatMap(variant => ['timeline.json', 'webm'].map(suffix => `case-12-20261219-3a6b6db-${variant}.${suffix}`))
    names.push('case-12-20261219-3a6b6db.webm')
    const found = setsOf(names.map((filename, index) => ({ id: index + 1, blob_id: `b${index}`, filename, title: 'Recording 2026-12-19 3a6b6db (type) · video' })))
    assert.deepEqual(found.map(set => [set.base, set.variant, set.files.length]), [
      ['case-12-20261219-3a6b6db', null, 1],
      ['case-12-20261219-3a6b6db-two_words', 'two-words', 2],
      ['case-12-20261219-3a6b6db-type', 'type', 2],
    ])
    assert.equal(found[2].title, 'Recording 2026-12-19 3a6b6db (type)')
    const listed = completeSetsOf('12', names.map((name, index) => ({ name, size: 1, lastModified: index })))
    assert.deepEqual(listed.map(set => [set.variant, set.files.length]), [[null, 1], ['two-words', 2], ['type', 2]])
  })

  it('accepts leap day only in a leap year', () => {
    assert.equal(setFileOf('case-SCH-TYP-06-20240229-abc.webm')?.date, '2024-02-29')
    assert.equal(setFileOf('case-SCH-TYP-06-20230229-abc.webm'), null)
  })

  it('groups the blobs of a reference into its sets', () => {
    const sets = setsOf([
      { id: 9, blob_id: 'b9', filename: 'case-SCH-TYP-06-20261219-3a6b6db.webm', title: 'Recording 2026-12-19 3a6b6db · video' },
      { id: 8, blob_id: 'b8', filename: 'case-SCH-TYP-06-20261219-3a6b6db.timeline.json', title: 'Recording 2026-12-19 3a6b6db · timeline' },
    ])
    assert.deepEqual(sets.map(set => [set.base, set.date, set.commit, set.files.length]), [['case-SCH-TYP-06-20261219-3a6b6db', '2026-12-19', '3a6b6db', 2]])
  })

  it('takes a store\'s file of the case only, its id without regard to case', () => {
    assert.equal(storeFileOf('case-SCH-TYP-06-20261219-3a6b6db.webm', 'sch-typ-06').caseId, 'SCH-TYP-06')
    assert.equal(storeFileOf('case-SCH-TYP-061-20261219-3a6b6db.webm', 'SCH-TYP-06'), null)
    assert.equal(storeFileOf('case-SCH-TYP-06-20261219-3a6b6db.x/../../secret', 'SCH-TYP-06'), null)
    assert.equal(storeFileOf('case-SCH-TYP-06-20261219-3a6b6db.web m', 'SCH-TYP-06'), null)
  })

  it('lists the complete sets of a case only, newest first: by day, then by their newest file', () => {
    const sets = completeSetsOf('SCH-TYP-06', [
      { name: 'case-SCH-TYP-06-20261218-1111111.webm', size: 1, lastModified: 50 },
      { name: 'case-SCH-TYP-06-20261219-2b2b2b2.webm', size: 2, lastModified: 10 },
      { name: 'case-SCH-TYP-06-20261219-3a6b6db.webm', size: 3, lastModified: 20 },
      { name: 'case-SCH-TYP-06-20261219-3a6b6db.timeline.json', size: 4, lastModified: 19 },
      { name: 'case-SCH-TYP-06-20261220-4444444.timeline.json', size: 5, lastModified: 90 },
      { name: 'case-SCH-TYP-07-20261221-5555555.webm', size: 6, lastModified: 99 },
      { name: 'notes.txt', size: 7, lastModified: 99 },
    ])
    assert.deepEqual(sets.map(set => set.base), ['case-SCH-TYP-06-20261219-3a6b6db', 'case-SCH-TYP-06-20261219-2b2b2b2', 'case-SCH-TYP-06-20261218-1111111'])
    assert.deepEqual(sets[0], {
      base: 'case-SCH-TYP-06-20261219-3a6b6db',
      date: '2026-12-19',
      commit: '3a6b6db',
      variant: null,
      title: null,
      files: [{ name: 'case-SCH-TYP-06-20261219-3a6b6db.timeline.json', size: 4 }, { name: 'case-SCH-TYP-06-20261219-3a6b6db.webm', size: 3 }],
    })
  })
})

describe('case search in a recording store', () => {
  it('sorts case IDs numerically before taking the first 200 matches', async () => {
    const cases = Array.from({ length: 202 }, (_, index) => `SCH-${202 - index}`)
    const store = { cases: async () => ['OTHER-1', ...cases] }

    const matches = await storeCases(store, '  sch-  ')

    assert.deepEqual(matches, Array.from({ length: 200 }, (_, index) => ({ id: `SCH-${index + 1}`, title: null })))
    assert.deepEqual(await storeCases(store, 'missing'), [])
  })
})

describe('the settings of a store', () => {
  it('reads a prefix as the runtime does, and refuses one a store cannot hold', () => {
    assert.deepEqual(prefixOf(''), [])
    assert.deepEqual(prefixOf(' /cli/recordings/ '), ['cli', 'recordings'])
    for (const prefix of ['a/../b', 'a//b', 'a\\b', 'c:', 'a/./b']) {
      assert.throws(() => prefixOf(prefix), /is not a prefix of a recording store/, prefix)
    }
  })

  it('takes a container\'s URL without a SAS or a path after the container', () => {
    assert.equal(containerOf('https://acct.blob.core.windows.net/recordings').href, 'https://acct.blob.core.windows.net/recordings')
    assert.equal(containerOf('http://127.0.0.1:10000/devstoreaccount1/recordings').pathname, '/devstoreaccount1/recordings')
    assert.throws(() => containerOf('https://acct.blob.core.windows.net/recordings?sv=1&sig=secret'), error => /RECORDINGS_SAS/.test(error.message) && !error.message.includes('secret'))
    assert.throws(() => containerOf('http://acct.blob.core.windows.net/recordings'), /not https/)
    assert.throws(() => containerOf('https://acct.blob.core.windows.net/'), /names no container/)
    assert.throws(() => containerOf('https://acct.blob.core.windows.net/recordings/cli'), /--prefix/)
    assert.throws(() => containerOf('recordings'), /takes the URL of a container/)
  })

  it('makes the store of --store, a container with the SAS of RECORDINGS_SAS before a sign-in', () => {
    const folder = storeOf('folder:recordings', { cwd: tmpdir(), prefix: 'cli' })
    assert.equal(folder.kind, 'folder')
    assert.equal(folder.root, join(tmpdir(), 'recordings'))
    assert.equal(folder.name, 'recordings/cli')

    const signIn = () => {
      throw new Error('no sign-in expected')
    }
    const blob = storeOf('blob:https://acct.blob.core.windows.net/recordings', { env: { RECORDINGS_SAS: '?sv=1&sig=x' }, token: signIn })
    assert.equal(blob.kind, 'blob')
    assert.equal(blob.name, 'acct/recordings')
    assert.equal(storeOf('blob:https://acct.blob.core.windows.net/recordings', { env: {}, token: signIn, prefix: 'cli' }).name, 'acct/recordings/cli')
    assert.throws(() => storeOf('ftp:recordings'), /folder:<path> or blob:<container URL>/)
    assert.throws(() => blobStore('https://acct.blob.core.windows.net/recordings'), /RECORDINGS_SAS/)
  })

  it('asks the Azure CLI for a token once, and again shortly before it expires', async () => {
    let asked = 0
    let expiresOn = Date.now() / 1000 + 3600
    const token = azureCliToken(async () => {
      asked++
      return JSON.stringify({ accessToken: `token-${asked}`, expires_on: expiresOn })
    })
    assert.equal(await token(), 'token-1')
    assert.equal(await token(), 'token-1')
    assert.equal(asked, 1)

    expiresOn = Date.now() / 1000 + 60
    const soon = azureCliToken(async () => JSON.stringify({ accessToken: `soon-${++asked}`, expires_on: expiresOn }))
    await soon()
    assert.match(await soon(), /^soon-3$/)

    const signedOut = azureCliToken(async () => {
      throw Object.assign(new Error('Command failed'), { stderr: "ERROR: Please run 'az login' to setup account.\n" })
    })
    await assert.rejects(signedOut, /run az login, or set RECORDINGS_SAS \(ERROR: Please run 'az login' to setup account\.\)/)
    await assert.rejects(azureCliToken(async () => '{"accessToken": "half'), error => error.message === 'az account get-access-token gave no JSON.')
  })

  it('asks the Azure CLI once for requests at the same time, and again after a failure', async () => {
    let asked = 0
    const token = azureCliToken(async () => {
      asked++
      await new Promise(done => setImmediate(done))
      if (asked === 1) {
        throw new Error('signed out')
      }

      return JSON.stringify({ accessToken: `token-${asked}`, expires_on: Date.now() / 1000 + 3600 })
    })

    const failed = await Promise.allSettled([token(), token(), token()])
    assert.deepEqual(failed.map(result => result.status), ['rejected', 'rejected', 'rejected'])
    assert.equal(asked, 1)
    assert.deepEqual(await Promise.all([token(), token(), token()]), ['token-2', 'token-2', 'token-2'])
    assert.equal(asked, 2)
  })

  it('passes an opaque Azure continuation marker through to the next listing request', async () => {
    const markers = []
    const store = blobStore('https://acct.blob.core.windows.net/recordings', {
      prefix: 'cli',
      token: async () => 'fake-token',
      fetch: async target => {
        markers.push(new URL(target).searchParams.get('marker'))
        if (markers.length === 1) {
          return new Response('<EnumerationResults><Blobs/><NextMarker>page+2&amp;next=/=</NextMarker></EnumerationResults>')
        }
        assert.equal(markers.length, 2)
        return new Response('<EnumerationResults><Blobs><BlobPrefix><Name>cli/SCH-2/</Name></BlobPrefix></Blobs></EnumerationResults>')
      },
    })

    assert.deepEqual(await store.cases(), ['SCH-2'])
    assert.deepEqual(markers, [null, 'page+2&next=/='])
  })

  it('reads a page of List Blobs: blobs, folders and the next marker', () => {
    const page = listingOf('<?xml version="1.0"?><EnumerationResults><Blobs>'
      + '<Blob><Name>cli/A&amp;B/x.webm</Name><Properties><Last-Modified>Sat, 19 Dec 2026 10:00:00 GMT</Last-Modified><Content-Length>12</Content-Length></Properties></Blob>'
      + '<BlobPrefix><Name>cli/SCH-TYP-06/</Name></BlobPrefix></Blobs><NextMarker>2!abc</NextMarker></EnumerationResults>')
    assert.deepEqual(page, {
      blobs: [{ name: 'cli/A&B/x.webm', size: 12, lastModified: Date.UTC(2026, 11, 19, 10) }],
      prefixes: ['cli/SCH-TYP-06/'],
      next: '2!abc',
    })
    assert.equal(listingOf('<EnumerationResults><Blobs /><NextMarker /></EnumerationResults>').next, '')
  })
})

// A GET to the helper with the given Host (or its own).
function get(port, path, { host, method = 'GET' } = {}) {
  return new Promise((done, failed) => {
    const sent = httpRequest({ host: '127.0.0.1', port, path, method, headers: { host: host ?? `127.0.0.1:${port}` } }, response => {
      const chunks = []
      response.on('data', chunk => chunks.push(chunk))
      response.on('end', () => {
        const body = Buffer.concat(chunks)
        const type = String(response.headers['content-type'] ?? '')
        done({ status: response.statusCode, headers: response.headers, body, json: type.startsWith('application/json') ? JSON.parse(body.toString('utf8')) : null })
      })
    })
    sent.on('error', failed)
    sent.end()
  })
}

async function listening(server) {
  await new Promise(done => server.listen(0, '127.0.0.1', done))
  return server.address().port
}

function closing(server) {
  server.closeAllConnections?.()
  return new Promise(done => server.close(() => done()))
}

const site = join(import.meta.dirname, '..', 'public')
const setOf = (id, day, commit) => `case-${id}-${day}-${commit}`

describe('the helper with a folder store', () => {
  let directory
  let store
  let helper
  let port

  before(async () => {
    directory = await mkdtemp(join(tmpdir(), 'recording-player-'))
    const files = {
      [`cli/SCH-TYP-06/${setOf('SCH-TYP-06', '20261218', '1111111')}.webm`]: [Date.UTC(2026, 11, 18, 9), 'older video'],
      [`cli/SCH-TYP-06/${setOf('SCH-TYP-06', '20261219', '2b2b2b2')}.webm`]: [Date.UTC(2026, 11, 19, 9), 'other commit'],
      [`cli/SCH-TYP-06/${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.vtt`]: [Date.UTC(2026, 11, 19, 10), 'WEBVTT'],
      [`cli/SCH-TYP-06/${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.timeline.json`]: [Date.UTC(2026, 11, 19, 10), '{}'],
      [`cli/SCH-TYP-06/${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.webm`]: [Date.UTC(2026, 11, 19, 10, 1), 'newest video'],
      [`cli/SCH-TYP-06/${setOf('SCH-TYP-06', '20261220', '4444444')}.timeline.json`]: [Date.UTC(2026, 11, 20), 'no video yet'],
      [`cli/SCH-TYP-06/${setOf('SCH-TYP-061', '20261219', '5555555')}.webm`]: [Date.UTC(2026, 11, 19), 'of another case'],
      [`cli/SCH-TYP-06/old/${setOf('SCH-TYP-06', '20261201', '0000000')}.webm`]: [Date.UTC(2026, 11, 1), 'nested'],
      'cli/SCH-TYP-06/notes.txt': [Date.UTC(2026, 11, 19), 'notes'],
      [`cli/SCH-TYP-07/${setOf('SCH-TYP-07', '20261219', '3a6b6db')}.webm`]: [Date.UTC(2026, 11, 19), 'video'],
      [`cli/ACC-01/${setOf('ACC-01', '20261219', '3a6b6db')}.webm`]: [Date.UTC(2026, 11, 19), 'video'],
      'cli/not a case/x.webm': [Date.UTC(2026, 11, 19), 'x'],
      'cli/readme.md': [Date.UTC(2026, 11, 19), 'a file, no case'],
      'secret.txt': [Date.UTC(2026, 11, 19), 'outside the store'],
    }
    for (const [path, [modified, content]] of Object.entries(files)) {
      const file = join(directory, 'store', ...path.split('/'))
      await mkdir(join(file, '..'), { recursive: true })
      await writeFile(file, content)
      await utimes(file, new Date(modified), new Date(modified))
    }

    store = folderStore('store', { cwd: directory, prefix: '/cli/' })
    helper = createHelper({ root: site, source: { kind: 'store', store } })
    port = await listening(helper)
  })

  after(async () => {
    await closing(helper)
    await rm(directory, { recursive: true, force: true })
  })

  it('lists the cases of the prefix, by a part of their id', async () => {
    assert.deepEqual(await storeCases(store, ''), [{ id: 'ACC-01', title: null }, { id: 'SCH-TYP-06', title: null }, { id: 'SCH-TYP-07', title: null }])
    assert.deepEqual((await storeCases(store, 'typ')).map(item => item.id), ['SCH-TYP-06', 'SCH-TYP-07'])
    assert.deepEqual(await storeCases(folderStore('missing', { cwd: directory }), ''), [])
  })

  it('lists a case\'s complete sets, newest first, and opens their files', async () => {
    const sets = completeSetsOf('SCH-TYP-06', await store.files('SCH-TYP-06'))
    assert.deepEqual(sets.map(set => set.base), [setOf('SCH-TYP-06', '20261219', '3a6b6db'), setOf('SCH-TYP-06', '20261219', '2b2b2b2'), setOf('SCH-TYP-06', '20261218', '1111111')])
    assert.deepEqual(sets[0].files.map(file => file.name), [
      `${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.timeline.json`,
      `${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.vtt`,
      `${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.webm`,
    ])
    assert.equal((await store.open('SCH-TYP-06', `${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.webm`)).toString('utf8'), 'newest video')
    await store.check()
    await assert.rejects(folderStore('missing', { cwd: directory }).check(), /is not there/)
  })

  it('names its source to the page', async () => {
    const answer = await get(port, '/source')
    assert.equal(answer.status, 200)
    assert.deepEqual(answer.json, { kind: 'folder', name: 'store/cli' })
  })

  it('answers the page\'s reads of the store', async () => {
    assert.deepEqual((await get(port, '/store/cases?q=sch')).json.map(item => item.id), ['SCH-TYP-06', 'SCH-TYP-07'])

    const sets = (await get(port, '/store/sets?case=SCH-TYP-06')).json
    assert.deepEqual(sets.map(set => `${set.date} ${set.commit} ${set.files.length}`), ['2026-12-19 3a6b6db 3', '2026-12-19 2b2b2b2 1', '2026-12-18 1111111 1'])
    assert.deepEqual((await get(port, '/store/sets?case=NONE-01')).json, [])

    const video = await get(port, `/store/raw/SCH-TYP-06/${encodeURIComponent(`${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.webm`)}`)
    assert.equal(video.status, 200)
    assert.equal(video.body.toString('utf8'), 'newest video')
    for (const [name, value] of Object.entries(RawHeaders)) {
      assert.equal(video.headers[name.toLowerCase()], value)
    }
  })

  it('refuses what is no file of a set of the case', async () => {
    assert.equal((await get(port, '/store/sets?case=..%2Fsecret')).status, 400)
    assert.equal((await get(port, '/store/raw/SCH-TYP-06/..%2F..%2Fsecret.txt')).status, 400)
    assert.equal((await get(port, '/store/raw/SCH-TYP-06/notes.txt')).status, 400)
    assert.equal((await get(port, `/store/raw/SCH-TYP-06/${setOf('SCH-TYP-07', '20261219', '3a6b6db')}.webm`)).status, 400)
    assert.equal((await get(port, `/store/raw/..%2F..%2F/${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.webm`)).status, 400)
    assert.equal((await get(port, `/store/raw/SCH-TYP-06/${setOf('SCH-TYP-06', '20261221', '9999999')}.webm`)).status, 404)
    assert.equal((await get(port, '/testiny/status')).status, 404)
  })

  it('serves the page that may connect to it, to localhost only', async () => {
    const page = await get(port, '/tools/recording-player/')
    assert.equal(page.status, 200)
    assert.match(page.body.toString('utf8'), /connect-src 'self'/)
    assert.equal((await get(port, '/source', { host: `evil.example:${port}` })).status, 403)
    assert.equal((await get(port, '/source', { method: 'POST' })).status, 405)
  })

  it('refuses a path it cannot read, and goes on', async () => {
    assert.equal((await get(port, '/%E0%A4%A')).status, 400)
    assert.equal((await get(port, '//')).status, 400)
    assert.equal((await get(port, '/source')).status, 200)
  })

  it('keeps a store at a root of the file system', async () => {
    const root = parse(directory).root
    await assert.rejects(folderStore(root).open('NONE-01', 'case-NONE-01-20261219-3a6b6db.webm'), error => error.code === 'ENOENT' && error.path !== undefined)
    await assert.rejects(folderStore(root).open('..', 'x'), error => error.code === 'ENOENT')
  })
})

describe('the helper with an Azure Blob container', () => {
  const sas = 'sv=2021-12-02&sp=rl&sig=c2VjcmV0K2tleQ%3D%3D'
  const signature = 'c2VjcmV0K2tleQ=='
  const bearer = 't0k3n'
  const blobs = {
    [`cli/SCH-TYP-06/${setOf('SCH-TYP-06', '20261218', '1111111')}.webm`]: ['Fri, 18 Dec 2026 09:00:00 GMT', 'older video'],
    [`cli/SCH-TYP-06/${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.timeline.json`]: ['Sat, 19 Dec 2026 10:00:00 GMT', '{}'],
    [`cli/SCH-TYP-06/${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.webm`]: ['Sat, 19 Dec 2026 10:01:00 GMT', 'newest video'],
    [`cli/SCH-TYP-06/${setOf('SCH-TYP-06', '20261220', '4444444')}.timeline.json`]: ['Sun, 20 Dec 2026 10:00:00 GMT', 'no video yet'],
    [`cli/SCH-TYP-06/old/${setOf('SCH-TYP-06', '20261201', '0000000')}.webm`]: ['Tue, 01 Dec 2026 10:00:00 GMT', 'nested'],
    [`cli/SCH-TYP-07/${setOf('SCH-TYP-07', '20261219', '3a6b6db')}.webm`]: ['Sat, 19 Dec 2026 10:00:00 GMT', 'video'],
    'cli/A&B/x.webm': ['Sat, 19 Dec 2026 10:00:00 GMT', 'no case'],
    [`other/SCH-TYP-09/${setOf('SCH-TYP-09', '20261219', '3a6b6db')}.webm`]: ['Sat, 19 Dec 2026 10:00:00 GMT', 'outside the prefix'],
  }
  const container = '/devstoreaccount1/recordings'
  const requests = []
  let blobService
  let containerUrl

  const xml = text => text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')

  // List Blobs with a delimiter, two entries a page, and Get Blob; a request without the SAS or the token is refused.
  function answer(request, response) {
    const url = new URL(request.url, 'http://127.0.0.1')
    requests.push({ path: url.pathname, query: url.searchParams, headers: request.headers })
    if (url.searchParams.get('sig') !== signature && request.headers.authorization !== `Bearer ${bearer}`) {
      response.writeHead(403, { 'Content-Type': 'application/xml' })
      return response.end('<Error><Code>AuthorizationFailure</Code></Error>')
    }

    if (url.pathname === container && url.searchParams.get('comp') === 'list') {
      const prefix = url.searchParams.get('prefix') ?? ''
      const entries = []
      for (const name of Object.keys(blobs).sort()) {
        const rest = name.slice(prefix.length)
        const cut = rest.indexOf(url.searchParams.get('delimiter') ?? '\u0000')
        if (!name.startsWith(prefix)) {
          continue
        } else if (cut < 0) {
          entries.push(`<Blob><Name>${xml(name)}</Name><Properties><Last-Modified>${blobs[name][0]}</Last-Modified><Content-Length>${Buffer.byteLength(blobs[name][1])}</Content-Length></Properties></Blob>`)
        } else if (!entries.includes(`<BlobPrefix><Name>${xml(prefix + rest.slice(0, cut + 1))}</Name></BlobPrefix>`)) {
          entries.push(`<BlobPrefix><Name>${xml(prefix + rest.slice(0, cut + 1))}</Name></BlobPrefix>`)
        }
      }

      const start = Number(url.searchParams.get('marker') ?? 0)
      const next = start + 2 < entries.length ? `<NextMarker>${start + 2}</NextMarker>` : '<NextMarker />'
      response.writeHead(200, { 'Content-Type': 'application/xml' })
      return response.end(`<?xml version="1.0" encoding="utf-8"?><EnumerationResults><Prefix>${xml(prefix)}</Prefix><Blobs>${entries.slice(start, start + 2).join('')}</Blobs>${next}</EnumerationResults>`)
    }

    const name = url.pathname.slice(container.length + 1).split('/').map(decodeURIComponent).join('/')
    if (url.pathname.startsWith(`${container}/`) && blobs[name]) {
      response.writeHead(200, { 'Content-Type': 'application/octet-stream' })
      return response.end(blobs[name][1])
    }

    response.writeHead(404)
    return response.end()
  }

  before(async () => {
    blobService = createServer(answer)
    containerUrl = `http://127.0.0.1:${await listening(blobService)}${container}`
  })

  after(async () => {
    await closing(blobService)
  })

  it('reads the cases and the complete sets of the prefix with the SAS, every page', async () => {
    requests.length = 0
    const store = blobStore(containerUrl, { prefix: 'cli', sas: `?${sas}` })
    assert.deepEqual((await storeCases(store, '')).map(item => item.id), ['SCH-TYP-06', 'SCH-TYP-07'])

    const sets = completeSetsOf('SCH-TYP-06', await store.files('SCH-TYP-06'))
    assert.deepEqual(sets.map(set => set.base), [setOf('SCH-TYP-06', '20261219', '3a6b6db'), setOf('SCH-TYP-06', '20261218', '1111111')])
    assert.deepEqual(sets[0].files, [{ name: `${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.timeline.json`, size: 2 }, { name: `${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.webm`, size: 12 }])
    assert.equal((await store.open('SCH-TYP-06', `${setOf('SCH-TYP-06', '20261219', '3a6b6db')}.webm`)).toString('utf8'), 'newest video')

    assert.ok(requests.some(item => item.query.get('marker') === '2'), 'a second page was read')
    assert.ok(requests.filter(item => item.query.get('comp') === 'list').every(item => ['cli/', 'cli/SCH-TYP-06/'].includes(item.query.get('prefix')) && item.query.get('delimiter') === '/'))
    for (const item of requests) {
      assert.equal(item.query.get('sig'), signature)
      assert.equal(item.headers['x-ms-version'], '2021-12-02')
      assert.equal(item.headers.authorization, undefined)
    }
  })

  it('reads with a bearer token when there is no SAS', async () => {
    requests.length = 0
    const store = blobStore(containerUrl, { prefix: 'cli', token: async () => bearer })
    assert.deepEqual((await storeCases(store, '07')).map(item => item.id), ['SCH-TYP-07'])
    assert.ok(requests.length > 0)
    for (const item of requests) {
      assert.equal(item.headers.authorization, `Bearer ${bearer}`)
      assert.equal(item.query.get('sig'), null)
    }
  })

  it('says what was refused, without the SAS', async () => {
    const refused = blobStore(containerUrl, { prefix: 'cli', sas: 'sv=2021-12-02&sig=wrong-signature' })
    await assert.rejects(storeCases(refused, ''), error => /Azure Blob answered 403 to the list of cli\//.test(error.message) && !error.message.includes('wrong-signature'))
    await assert.rejects(refused.check(), /Storage Blob Data Reader/)
    const store = blobStore(containerUrl, { prefix: 'cli', sas })
    await assert.rejects(store.open('SCH-TYP-06', `${setOf('SCH-TYP-06', '20261221', '9999999')}.webm`), error => error.code === 'ENOENT')
  })

  it('serves the container\'s sets to the page, which never sees the SAS', async () => {
    const helper = createHelper({ root: site, source: { kind: 'store', store: blobStore(containerUrl, { prefix: 'cli', sas }) } })
    const port = await listening(helper)
    try {
      const source = await get(port, '/source')
      assert.deepEqual(source.json, { kind: 'blob', name: `127.0.0.1:${new URL(containerUrl).port}${container}/cli` })

      const sets = await get(port, '/store/sets?case=SCH-TYP-06')
      assert.deepEqual(sets.json.map(set => set.base), [setOf('SCH-TYP-06', '20261219', '3a6b6db'), setOf('SCH-TYP-06', '20261218', '1111111')])

      const video = await get(port, `/store/raw/SCH-TYP-06/${setOf('SCH-TYP-06', '20261218', '1111111')}.webm`)
      assert.equal(video.status, 200)
      assert.equal(video.body.toString('utf8'), 'older video')
      assert.equal(video.headers['content-disposition'], 'attachment')

      assert.equal((await get(port, `/store/raw/SCH-TYP-06/${setOf('SCH-TYP-06', '20261221', '9999999')}.webm`)).status, 404)
      for (const answered of [source, sets, video]) {
        assert.ok(!answered.body.toString('utf8').includes(signature) && !answered.body.toString('utf8').includes('sig='))
      }
    } finally {
      await closing(helper)
    }
  })
})
