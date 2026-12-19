// The recording player with Testiny: serves the player (public/tools/recording-player/) on this machine and forwards
// its few reads to Testiny's API with an API key, so the page can list a case's recordings and open one. Testiny's API
// answers browsers only on its own origin (app.testiny.io), so a page elsewhere cannot call it itself.
//
//   node tools/recording-player-server.mjs [--port 4180] [--secrets-project <path to a .csproj folder>]
//
// The key comes from TESTINY_API_KEY, or else from Reporting:Testiny:ApiKey in the .NET user secrets of the project
// (src/Platform/UI.Admin.AutomationTests/src by default, through `dotnet user-secrets list`). It stays in this process:
// the page never sees it. The server listens on 127.0.0.1 only, answers only to a Host of localhost or 127.0.0.1 on its
// port, forwards only the reads below, and serves the page with a Content Security Policy that lets it connect to this
// server and nowhere else. No dependencies: Node 22 or later.
//
//   GET /testiny/status                           { ok, projects: [{ id, key, name }] } (the projects the key may read)
//   GET /testiny/cases?project=<id>&q=<text|id>   [{ id, title }] (a number or "TC-12" is a case id, else a title search)
//   GET /testiny/sets?project=<id>&case=<id>      [{ base, date, commit, title, files: [{ id, blobId, name }] }], newest first
//   GET /testiny/raw/<id>/<blobId>                the file's content, as an inert download
import { execFileSync } from 'node:child_process'
import { readFile } from 'node:fs/promises'
import { createServer } from 'node:http'
import { dirname, extname, join, normalize, resolve, sep } from 'node:path'
import { fileURLToPath } from 'node:url'

const Api = 'https://app.testiny.io/api/v1/'
const Types = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.png': 'image/png',
  '.webm': 'video/webm',
  '.vtt': 'text/vtt; charset=utf-8',
  '.srt': 'application/x-subrip; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.log': 'text/plain; charset=utf-8',
  '.cast': 'application/x-asciicast; charset=utf-8',
}

// A published set's file: case-<id>-<yyyyMMdd>-<commit7> and its suffix (TestinyRecordingPublisher).
const SetFile = /^(case-(\d+)-(\d{8})-([^.]+))\.(.+)$/

// The sets in the blobs of a case, newest first (the largest blob id of a set is its newest upload).
export function setsOf(blobs) {
  const sets = new Map()
  for (const blob of blobs) {
    const match = SetFile.exec(String(blob.filename ?? ''))
    if (!match || !blob.id || !blob.blob_id) {
      continue
    }

    const [, base, , date, commit] = match
    const set = sets.get(base) ?? { base, date: `${date.slice(0, 4)}-${date.slice(4, 6)}-${date.slice(6)}`, commit, title: null, newest: 0, files: [] }
    set.files.push({ id: blob.id, blobId: blob.blob_id, name: blob.filename })
    set.newest = Math.max(set.newest, blob.id)
    set.title ??= typeof blob.title === 'string' ? blob.title.replace(/\s*·\s*[^·]*$/, '') : null
    sets.set(base, set)
  }

  return [...sets.values()]
    .sort((left, right) => right.newest - left.newest)
    .map(({ newest, ...set }) => ({ ...set, files: set.files.sort((left, right) => left.name.localeCompare(right.name)) }))
}

// A Host header of this server: localhost or 127.0.0.1 on its port (a page of another name that resolves here, a DNS
// rebinding, is refused).
// Every item of a paged find: the pages one after another until one comes back short, so a case with many recordings
// keeps its oldest sets.
export async function everyPage(page, limit = 500) {
  const items = []
  for (let offset = 0; ; offset += limit) {
    const found = (await page(offset, limit)) ?? []
    items.push(...found)
    if (found.length < limit) {
      return items
    }
  }
}

export function isLocalHost(host, port) {
  return host === `localhost:${port}` || host === `127.0.0.1:${port}`
}

// The page as this server serves it: allowed to connect to this server (its own origin), nowhere else.
export function withLocalConnect(html) {
  return html.replace("connect-src 'none'", "connect-src 'self'")
}

// A case id from "12", "TC-12" or "tc 12"; null for a text.
export function caseIdOf(query) {
  const match = /^\s*(?:tc[-\s]?)?(\d+)\s*$/i.exec(String(query ?? ''))
  return match ? Number(match[1]) : null
}

function keyFrom(secretsProject) {
  if (process.env.TESTINY_API_KEY) {
    return process.env.TESTINY_API_KEY.trim()
  }

  try {
    const prefix = 'Reporting:Testiny:ApiKey = '
    const listed = execFileSync('dotnet', ['user-secrets', 'list', '--project', secretsProject], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] })
    const line = listed.split(/\r?\n/).find(item => item.startsWith(prefix))
    return line ? line.slice(prefix.length).trim() : null
  } catch {
    return null
  }
}

// An answer of Testiny that is not a success: its status and its code (API_ACCESS_DENIED, API_DATA_NOT_FOUND, …).
export class TestinyError extends Error {
  constructor(status, code, method, path) {
    super(`Testiny answered ${status}${code ? ` (${code})` : ''} to ${method} ${path.split('?')[0]}`)
    this.status = status
    this.code = code
  }
}

async function testiny(key, method, path, body) {
  const response = await fetch(Api + path, {
    method,
    headers: { 'X-Api-Key': key, Accept: 'application/json', ...(body ? { 'Content-Type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  })
  if (!response.ok) {
    const answer = await response.json().catch(() => ({}))
    throw new TestinyError(response.status, typeof answer.code === 'string' ? answer.code : null, method, path)
  }

  return response
}

// The projects the key may read. project/find refuses a key that may read only some projects (API_ACCESS_DENIED for
// the first one it may not), so then each project is read by its id, 1 up, a batch at a time, until a batch has no
// project at all (most ids).
export async function projectsOf(find, read, { batch = 8, most = 64 } = {}) {
  try {
    return await find()
  } catch (error) {
    if (error?.code !== 'API_ACCESS_DENIED') {
      throw error
    }
  }

  const projects = []
  for (let first = 1; first <= most; first += batch) {
    const ids = Array.from({ length: Math.min(batch, most - first + 1) }, (_, index) => first + index)
    const found = await Promise.all(ids.map(async id => {
      try {
        return await read(id)
      } catch (error) {
        if (error?.code === 'API_ACCESS_DENIED') {
          return 'denied'
        }

        if (error?.status === 404 || error?.code === 'API_DATA_NOT_FOUND') {
          return null
        }

        throw error
      }
    }))
    projects.push(...found.filter(item => item && typeof item === 'object'))
    if (found.every(item => item === null)) {
      break
    }
  }

  return projects
}

const projectOf = item => ({ id: item.id, key: item.project_key, name: item.name })

// The headers of a blob of Testiny: a download of bytes, never a document of the helper's origin (an attachment may be
// anyone's HTML); the player reads it with fetch(…).blob().
export const RawHeaders = Object.freeze({
  'Content-Type': 'application/octet-stream',
  'Content-Disposition': 'attachment',
  'Content-Security-Policy': "sandbox; default-src 'none'",
  'Cache-Control': 'no-store',
  'X-Content-Type-Options': 'nosniff',
})

function send(response, status, type, body) {
  response.writeHead(status, { 'Content-Type': type, 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' })
  response.end(body)
}

const json = (response, value, status = 200) => send(response, status, 'application/json; charset=utf-8', JSON.stringify(value))

async function serveTestiny(key, url, response) {
  const project = Number(url.searchParams.get('project'))
  if (url.pathname === '/testiny/status') {
    const projects = await projectsOf(
      async () => (await (await testiny(key, 'POST', 'project/find', {})).json()).data.map(projectOf),
      async id => projectOf(await (await testiny(key, 'GET', `project/${id}`)).json()))
    return json(response, { ok: true, projects })
  }

  const raw = /^\/testiny\/raw\/(\d+)\/([A-Za-z0-9_-]+)$/.exec(url.pathname)
  if (raw) {
    const file = await testiny(key, 'GET', `blob/raw/${raw[1]}/${raw[2]}`)
    response.writeHead(200, RawHeaders)
    return response.end(Buffer.from(await file.arrayBuffer()))
  }

  if (!Number.isInteger(project) || project < 1) {
    return json(response, { error: 'project is not a project id' }, 400)
  }

  if (url.pathname === '/testiny/cases') {
    const id = caseIdOf(url.searchParams.get('q'))
    const text = (url.searchParams.get('q') ?? '').trim()
    const filter = id ? { project_id: project } : { project_id: project, ...(text ? { title: { op: 'like', value: `%${text}%` } } : {}) }
    const found = await (await testiny(key, 'POST', 'testcase/find', { ...(id ? { ids: [id] } : {}), filter, pagination: { limit: 50 } })).json()
    return json(response, found.data.map(item => ({ id: item.id, title: item.title })))
  }

  if (url.pathname === '/testiny/sets') {
    const id = Number(url.searchParams.get('case'))
    if (!Number.isInteger(id) || id < 1) {
      return json(response, { error: 'case is not a case id' }, 400)
    }

    const blobs = await everyPage(async (offset, limit) => (await (await testiny(key, 'POST', 'blob/find', {
      filter: { project_id: project, filename: { op: 'like', value: `case-${id}-%` } },
      order: [{ column: 'id', order: 'desc' }],
      pagination: { offset, limit },
    })).json()).data)
    return json(response, setsOf(blobs))
  }

  return json(response, { error: 'not found' }, 404)
}

async function serveFile(root, url, response) {
  let path = decodeURIComponent(url.pathname)
  if (path === '/' || path === '/tools/recording-player') {
    response.writeHead(302, { Location: '/tools/recording-player/' })
    return response.end()
  }

  if (path.endsWith('/')) {
    path += 'index.html'
  }

  const file = normalize(join(root, path))
  if (!file.startsWith(root + sep)) {
    return send(response, 404, 'text/plain', 'Not found')
  }

  try {
    const body = await readFile(file)
    const type = Types[extname(file).toLowerCase()] ?? 'application/octet-stream'
    return send(response, 200, type, extname(file) === '.html' ? withLocalConnect(body.toString('utf8')) : body)
  } catch {
    return send(response, 404, 'text/plain', 'Not found')
  }
}

function argument(name, fallback) {
  const index = process.argv.indexOf(name)
  return index >= 0 && process.argv[index + 1] ? process.argv[index + 1] : fallback
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const site = resolve(dirname(fileURLToPath(import.meta.url)), '..')
  const root = join(site, 'public')
  const port = Number(argument('--port', '4180'))
  const secretsProject = argument('--secrets-project', resolve(site, '../../src/Platform/UI.Admin.AutomationTests/src'))
  const key = keyFrom(secretsProject)
  if (!key) {
    console.error('No Testiny API key: set TESTINY_API_KEY, or Reporting:Testiny:ApiKey in the user secrets of --secrets-project.')
    process.exit(1)
  }

  createServer(async (request, response) => {
    if (!isLocalHost(request.headers.host, port)) {
      return send(response, 403, 'text/plain', 'Only localhost')
    }

    if (request.method !== 'GET') {
      return send(response, 405, 'text/plain', 'GET only')
    }

    const url = new URL(request.url, `http://localhost:${port}`)
    try {
      return url.pathname.startsWith('/testiny/') ? await serveTestiny(key, url, response) : await serveFile(root, url, response)
    } catch (error) {
      return json(response, { error: error.message }, 502)
    }
  }).listen(port, '127.0.0.1', () => {
    console.log(`The recording player with Testiny: http://localhost:${port}/tools/recording-player/`)
  })
}
