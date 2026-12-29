// The sites of the browser tests, on free ports: the page as the local helper serves it, over a recording store in a
// folder or a Testiny of the test's own, and the public page, which may connect nowhere. The fixture also keeps the
// generated videos of a worker, because each takes a moment to encode.
import { mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises'
import { createServer } from 'node:http'
import { tmpdir } from 'node:os'
import { extname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { expect, test as base } from '@playwright/test'
import { createHelper, folderStore } from '../../../tools/recording-player-server.mjs'
import { videoOf } from './recordings.mjs'

const root = resolve(fileURLToPath(import.meta.url), '../../../../public')
const Page = '/tools/recording-player/'
const Types = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.png': 'image/png' }

async function listen(server) {
  await new Promise(done => server.listen(0, '127.0.0.1', done))
  return { url: `http://localhost:${server.address().port}${Page}`, close: () => new Promise(done => {
    server.closeAllConnections()
    server.close(done)
  }) }
}

// The page of the docs site: its files as they are.
const publicSite = () => createServer(async (request, response) => {
  const path = new URL(request.url, 'http://localhost').pathname
  try {
    const body = await readFile(join(root, path.endsWith('/') ? `${path}index.html` : path))
    response.writeHead(200, { 'Content-Type': Types[extname(path)] ?? Types['.html'] })
    response.end(body)
  } catch {
    response.writeHead(404).end()
  }
})

// A Testiny that holds the sets of a project's cases: the answers of its API that the helper asks for.
function testinyOf({ project = { id: 1, project_key: '2SP', name: 'Admin UI' }, cases = [], sets = [] }) {
  const blobs = sets.flatMap(set => Object.entries(set.files).map(([filename, content]) => ({ filename, content }))).map((blob, index) => ({ ...blob, id: index + 1, blob_id: `b${index + 1}` }))
  const answer = (body, status = 200) => new Response(Buffer.isBuffer(body) ? body : JSON.stringify(body), { status })
  return async (url, { body } = {}) => {
    const path = new URL(url).pathname.replace(/^\/api\/v1\//, '')
    const asked = body ? JSON.parse(body) : null
    if (path === 'project/find') {
      return answer({ data: [project] })
    }

    if (path === 'testcase/find') {
      return answer({ data: cases.filter(item => (asked.ids ? asked.ids.includes(item.id) : true)) })
    }

    if (path === 'blob/find') {
      const prefix = asked.filter.filename.value.replace(/%$/, '')
      return answer({ data: asked.pagination.offset > 0 ? [] : blobs.filter(blob => blob.filename.startsWith(prefix)).reverse().map(({ content, ...blob }) => blob) })
    }

    const raw = /^blob\/raw\/(\d+)\//.exec(path)
    const blob = raw && blobs.find(item => item.id === Number(raw[1]))
    return blob ? answer(blob.content) : answer({}, 404)
  }
}

export const test = base.extend({
  // A folder of the test's own, with the sets it adds: store.add('SCH-TYP-06', set).
  store: async ({}, use) => {
    const path = await mkdtemp(join(tmpdir(), 'recording-player-'))
    await use({
      path,
      async add(caseId, set) {
        await mkdir(join(path, caseId), { recursive: true })
        for (const [name, content] of Object.entries(set.files)) {
          await writeFile(join(path, caseId, name), content)
        }

        return set
      },
    })
    await rm(path, { recursive: true, force: true })
  },

  // The page served by the helper over the store.
  storeSite: async ({ store }, use) => {
    const site = await listen(createHelper({ root, source: { kind: 'store', store: folderStore(store.path) } }))
    await use(site.url)
    await site.close()
  },

  // The page served by the helper over a Testiny with the given sets: await testinySite({ cases, sets }).
  testinySite: async ({}, use) => {
    const sites = []
    await use(async options => {
      const site = await listen(createHelper({ root, source: { kind: 'testiny', key: 'key', projects: [], fetch: testinyOf(options) } }))
      sites.push(site)
      return site.url
    })
    await Promise.all(sites.map(site => site.close()))
  },

  publicPage: async ({}, use) => {
    const site = await listen(publicSite())
    await use(site.url)
    await site.close()
  },

  // The video of a timeline, encoded once per worker for equal arguments: await video(timeline, scenes, options).
  encoder: [async ({ browser }, use) => {
    const site = await listen(publicSite())
    const page = await browser.newPage()
    await page.goto(site.url)
    const made = new Map()
    await use((timeline, scenes, options) => {
      const key = JSON.stringify([timeline.video, timeline.events, timeline.steps, scenes, options])
      if (!made.has(key)) {
        made.set(key, videoOf(page, timeline, scenes, options))
      }

      return made.get(key)
    })
    await page.close()
    await site.close()
  }, { scope: 'worker' }],

  video: async ({ encoder }, use) => use(encoder),

  // Every page of a test ends without an error of its scripts, and without anything its policy refused.
  page: async ({ page }, use) => {
    const problems = []
    page.on('pageerror', error => problems.push(String(error)))
    page.on('console', message => {
      if (message.type() === 'error' && !/Failed to load resource/.test(message.text())) {
        problems.push(message.text())
      }
    })
    await use(page)
    expect(problems, 'errors of the page').toEqual([])
  },
})

export { expect }

// The files of a set for a file input or a drop.
export const uploadOf = (...sets) => sets.flatMap(set => Object.entries(set.files).map(([name, buffer]) => ({ name, mimeType: 'application/octet-stream', buffer })))

// Drops the files on the page, as a viewer does with files of the desktop.
export async function drop(page, files) {
  const transfer = await page.evaluateHandle(items => {
    const data = new DataTransfer()
    for (const { name, text } of items) {
      data.items.add(new File([Uint8Array.from(atob(text), letter => letter.charCodeAt(0))], name))
    }

    return data
  }, files.map(file => ({ name: file.name, text: file.buffer.toString('base64') })))
  await page.dispatchEvent('body', 'dragenter', { dataTransfer: transfer })
  await page.dispatchEvent('body', 'drop', { dataTransfer: transfer })
}

// Drops folders with files on the page: { folder, files }. A script cannot put folders into a DataTransfer, so the event
// gets one of its own, with the entries that a browser has for them.
export async function dropFolders(page, folders) {
  await page.evaluate(dropped => {
    const entryOf = ({ name, text }) => ({ name, isFile: true, file: resolve => resolve(new File([Uint8Array.from(atob(text), letter => letter.charCodeAt(0))], name)) })
    const items = dropped.map(({ folder, files }) => ({
      kind: 'file',
      webkitGetAsEntry: () => ({
        name: folder,
        isDirectory: true,
        createReader: () => {
          const batches = [files.map(entryOf), []]
          return { readEntries: resolve => resolve(batches.shift()) }
        },
      }),
    }))
    document.body.dispatchEvent(Object.assign(new Event('drop', { bubbles: true, cancelable: true }), { dataTransfer: { types: ['Files'], items } }))
  }, folders.map(({ folder, files }) => ({ folder, files: files.map(({ name, buffer }) => ({ name, text: buffer.toString('base64') })) })))
}

// The time of the video, in ms.
export const timeOf = locator => locator.evaluate(video => video.currentTime * 1000)
