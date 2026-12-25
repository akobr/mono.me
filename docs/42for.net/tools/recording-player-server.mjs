// The recording player with its source: serves the player (public/tools/recording-player/) on this machine and reads
// the recordings of a case for it, from Testiny or from a recording store, a folder or an Azure Blob container. Testiny's
// API answers browsers only on its own origin (app.testiny.io), and a store needs the file system or a credential, so a
// page elsewhere cannot read them itself.
//
//   node tools/recording-player-server.mjs [--port 4180] [--secrets-project <path to a .csproj folder>] [--project <id>[,<id>…]]
//   node tools/recording-player-server.mjs --store folder:<path> [--prefix <prefix>] [--port 4180]
//   node tools/recording-player-server.mjs --store blob:<container URL> [--prefix <prefix>] [--port 4180]
//
// Any other argument, an option without its value and one given twice stop the helper: some npm in PowerShell takes the
// bare -- of `npm run player -- --project 2` away and passes on only the 2, and the helper would start without the option.
//
// Testiny, without --store: the key comes from TESTINY_API_KEY, or else from Reporting:Testiny:ApiKey in the .NET user
// secrets of the project (src/Platform/UI.Admin.AutomationTests/src by default, through `dotnet user-secrets list`).
//
// The page offers every project of the account. Testiny refuses that list (403) to a key that may not read all of them;
// then the helper reads the projects it was told of, one by one, and offers those that the key may read. They are the
// ids of the first of these that names any:
//   1. --project <id>[,<id>…];
//   2. TESTINY_PROJECT_ID, in the same form;
//   3. Reporting:Testiny:ProjectId in the user secrets of --secrets-project;
//   4. the same setting in the testsettings*.json files of that folder: testsettings.json first, then the others by
//      their names. A profile may report to a project of its own, so files that name different projects add up.
// An id is a positive whole number. Anything else in --project or TESTINY_PROJECT_ID stops the helper; in the user
// secrets and the settings it names no project, such as the 0 of a setting that is not set.
//
// A recording store (Recording:Store of the tests): the sets of a case are the files
// <prefix>/<case id>/case-<id>-<yyyyMMdd>-<commit7>[-<variant>].<suffix>, a set per variant of a data-driven test, and
// only a complete set, whose video is there, is listed. --prefix is the store's Recording:Store:Prefix. A folder's path
// is relative to the directory the command was run in. A container, https://<account>.blob.core.windows.net/<container>,
// is read with the SAS of RECORDINGS_SAS, or else with a token of `az account get-access-token --resource
// https://storage.azure.com/` (the Storage Blob Data Reader role); its URL takes no query, so that no SAS is on a command
// line.
//
// The key, the SAS and the token stay in this process: the page never sees them. The server listens on 127.0.0.1 only,
// answers only to a Host of localhost or 127.0.0.1 on its port, forwards only the reads below, and serves the page with
// a Content Security Policy that lets it connect to this server and nowhere else. No dependencies: Node 22 or later.
//
//   GET /source                                   { kind: "testiny" } or { kind: "folder" | "blob", name } of the store
//   GET /testiny/status                           { ok, projects: [{ id, key, name }] }, with named: true when these are only the projects it was told of
//   GET /testiny/cases?project=<id>&q=<text|id>   [{ id, title }] (a number or "TC-12" is a case id, else a title search)
//   GET /testiny/sets?project=<id>&case=<id>      [{ base, date, commit, variant, title, files: [{ id, blobId, name }] }], newest first
//   GET /testiny/raw/<id>/<blobId>                the file's content, as an inert download
//   GET /store/cases?q=<text>                     [{ id, title: null }], the cases whose id holds the text
//   GET /store/sets?case=<id>                     [{ base, date, commit, variant, title: null, files: [{ name, size }] }], the complete sets, newest first
//   GET /store/raw/<case id>/<file name>          the file's content, as an inert download
//
// The variant of a set is the $name of the variant of the test it recorded, null for a test without JSON models.
import { exec, execFileSync } from 'node:child_process'
import { readdir, readFile, stat } from 'node:fs/promises'
import { createServer } from 'node:http'
import { basename, dirname, extname, join, normalize, resolve, sep } from 'node:path'
import { fileURLToPath } from 'node:url'
import { promisify } from 'node:util'

const Api = 'https://app.testiny.io/api/v1/'
const Options = ['--port', '--secrets-project', '--project', '--store', '--prefix']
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

// A case id that can name a set (RecordingSetName): letters, digits, '.', '_' and '-', starting and ending with a letter
// or a digit, e.g. 181 or SCH-TYP-06.
export const CaseId = /^[A-Za-z0-9](?:[A-Za-z0-9._-]*[A-Za-z0-9])?$/

// A set's file: case-<id>-<yyyyMMdd>-<commit7>, -<variant> for a set of a variant of a data-driven test, and its suffix
// (RecordingSetName). The id runs up to the last -<date>-<commit> before the variant or the suffix, so it may contain
// '-': case-SCH-TYP-06-20261219-3a6b6db.timeline.json is the timeline of SCH-TYP-06. The commit is at most 7 letters,
// digits and '_'; the variant is its $name with each '-' written as '_', case-491-20261219-3a6b6db-two_words.webm.
// Groups: 1 the base name, 2 the case id, 3 the day, 4 the commit, 5 the variant, 6 the suffix.
export const SetFile = /^(case-([A-Za-z0-9](?:[A-Za-z0-9._-]*[A-Za-z0-9])?)-(\d{8})-([A-Za-z0-9_]{1,7})(?:-([A-Za-z0-9_]+))?)\.(.+)$/

// The characters of a file a store keeps (RecordingStoreSets): no separator, space or other character a path could
// misread.
const StoreName = /^[A-Za-z0-9._-]+$/

// The parts of a set's file name ({ base, caseId, date: "yyyy-MM-dd", commit, variant, suffix }; variant the $name with
// '-' again, null without one), or null for another name, such as one whose date is no real day.
export function setFileOf(name) {
  const match = SetFile.exec(String(name ?? ''))
  if (!match) {
    return null
  }

  const [, base, caseId, digits, commit, variant, suffix] = match
  const date = `${digits.slice(0, 4)}-${digits.slice(4, 6)}-${digits.slice(6)}`
  return isDay(date) ? { base, caseId, date, commit, variant: variant?.replaceAll('_', '-') ?? null, suffix } : null
}

// Whether yyyy-MM-dd is a real day: 2026-02-30 would be read as 2026-03-02.
function isDay(date) {
  const read = new Date(`${date}T00:00:00Z`)
  return !Number.isNaN(read.getTime()) && read.toISOString().startsWith(date)
}

// The sets in the blobs of a case, newest first (the largest blob id of a set is its newest upload).
export function setsOf(blobs) {
  const sets = new Map()
  for (const blob of blobs) {
    const file = setFileOf(blob.filename)
    if (!file || !blob.id || !blob.blob_id) {
      continue
    }

    const { base, date, commit, variant } = file
    const set = sets.get(base) ?? { base, date, commit, variant, title: null, newest: 0, files: [] }
    set.files.push({ id: blob.id, blobId: blob.blob_id, name: blob.filename })
    set.newest = Math.max(set.newest, blob.id)
    set.title ??= typeof blob.title === 'string' ? blob.title.replace(/\s*·\s*[^·]*$/, '') : null
    sets.set(base, set)
  }

  return [...sets.values()]
    .sort((left, right) => right.newest - left.newest)
    .map(({ newest, ...set }) => ({ ...set, files: set.files.sort((left, right) => left.name.localeCompare(right.name)) }))
}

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

// A Host header of this server: localhost or 127.0.0.1 on its port (a page of another name that resolves here, a DNS
// rebinding, is refused).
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

// The file of a store's set of the case, or null for a name that is not one: a set's file of that case (the id compared
// without regard to case, as RecordingSet.Group does) of a store's characters only.
export function storeFileOf(name, caseId) {
  const file = StoreName.test(String(name ?? '')) ? setFileOf(name) : null
  return file && file.caseId.toLowerCase() === String(caseId ?? '').toLowerCase() ? file : null
}

// The complete sets of a case among a store's files ({ name, size, lastModified } of the case's folder), newest first: by
// day, then by their newest file. A set without its video is left out: a publisher writes the video last.
export function completeSetsOf(caseId, files) {
  const sets = new Map()
  for (const item of files) {
    const file = storeFileOf(item.name, caseId)
    if (!file) {
      continue
    }

    const set = sets.get(file.base) ?? { base: file.base, date: file.date, commit: file.commit, variant: file.variant, title: null, newest: 0, video: false, files: [] }
    set.files.push({ name: item.name, size: Number(item.size) || 0 })
    set.newest = Math.max(set.newest, Number(item.lastModified) || 0)
    set.video ||= file.suffix.toLowerCase() === 'webm'
    sets.set(file.base, set)
  }

  return [...sets.values()]
    .filter(set => set.video)
    .sort((left, right) => right.date.localeCompare(left.date) || right.newest - left.newest || right.base.localeCompare(left.base))
    .map(({ newest, video, ...set }) => ({ ...set, files: set.files.sort((left, right) => left.name.localeCompare(right.name)) }))
}

// The cases of a store whose id holds the text (without regard to case), in the order of their ids; at most 200.
export async function storeCases(store, query) {
  const text = String(query ?? '').trim().toLowerCase()
  return (await store.cases())
    .filter(id => !text || id.toLowerCase().includes(text))
    .sort((left, right) => left.localeCompare(right, 'en', { numeric: true }))
    .slice(0, 200)
    .map(id => ({ id, title: null }))
}

// The names of a store's prefix (Recording:Store:Prefix), trimmed of spaces and '/' as the runtime does; none is empty,
// '.' or '..', or holds '\', ':', *?"<>| or a control character (RecordingStorePaths).
export function prefixOf(text) {
  const trimmed = String(text ?? '').trim().replace(/^\/+|\/+$/g, '')
  if (!trimmed) {
    return []
  }

  const names = trimmed.split('/')
  if (names.some(name => !name || name === '.' || name === '..' || /[\\:*?"<>|\u0000-\u001f\u007f-\u009f]/.test(name))) {
    throw new Error(`--prefix '${text}' is not a prefix of a recording store: names separated by '/', none empty, '.' or '..', and none with '\\', ':', *?"<>| or a control character.`)
  }

  return names
}

function notFound(what) {
  return Object.assign(new Error(`${what} is not there.`), { code: 'ENOENT' })
}

async function entriesOf(folder) {
  try {
    return await readdir(folder, { withFileTypes: true })
  } catch (error) {
    if (error.code === 'ENOENT' || error.code === 'ENOTDIR') {
      return []
    }

    throw error
  }
}

// A folder store (Recording:Store:Folder): the files <path>/<prefix>/<case id>/<file name>; a relative path is resolved
// against cwd.
export function folderStore(path, { prefix = '', cwd = process.cwd() } = {}) {
  const root = resolve(cwd, String(path))
  const names = prefixOf(prefix)
  const base = join(root, ...names)
  // A root of the file system (/, C:\) ends with the separator already.
  const within = base.endsWith(sep) ? base : base + sep
  const inside = (...parts) => {
    const full = normalize(join(base, ...parts))
    if (!full.startsWith(within)) {
      throw notFound(parts.join('/'))
    }

    return full
  }

  return {
    kind: 'folder',
    name: [basename(root) || root, ...names].join('/'),
    root,
    async check() {
      const info = await stat(root).catch(() => null)
      if (!info?.isDirectory()) {
        throw new Error(`The folder of --store, ${root}, is not there.`)
      }
    },
    async cases() {
      return (await entriesOf(base)).filter(entry => entry.isDirectory() && CaseId.test(entry.name)).map(entry => entry.name)
    },
    async files(caseId) {
      const folder = inside(caseId)
      const entries = (await entriesOf(folder)).filter(entry => entry.isFile())
      return Promise.all(entries.map(async entry => {
        const info = await stat(join(folder, entry.name))
        return { name: entry.name, size: info.size, lastModified: info.mtimeMs }
      }))
    },
    async open(caseId, name) {
      return readFile(inside(caseId, name))
    },
  }
}

// The host of a storage account in Azure: <account>.blob.core.windows.net.
const AccountHost = /^([a-z0-9]+)\.blob\.core\.windows\.net$/i

// The URL of a container: https, or http on this machine (Azurite); without a query, a fragment or credentials, so that
// no SAS is on a command line.
export function containerOf(text) {
  let url
  try {
    url = new URL(String(text ?? ''))
  } catch {
    throw new Error('--store blob: takes the URL of a container, such as https://<account>.blob.core.windows.net/<container>.')
  }

  const local = ['localhost', '127.0.0.1', '[::1]'].includes(url.hostname)
  if (url.protocol !== 'https:' && !(url.protocol === 'http:' && local)) {
    throw new Error('The URL of the container is not https (http only on this machine, such as Azurite).')
  }

  if (url.search || url.hash || url.username || url.password) {
    throw new Error('The URL of the container takes no query or credentials: give its SAS in RECORDINGS_SAS, so that it is not on a command line.')
  }

  const path = url.pathname.replace(/\/+$/, '').slice(1)
  if (!path) {
    throw new Error('The URL of the container names no container: https://<account>.blob.core.windows.net/<container>.')
  }

  // In Azure the first name of the path is the container, and the rest would be a blob's.
  if (AccountHost.test(url.hostname) && path.includes('/')) {
    throw new Error('The URL of the container has a path after the container: give that path as --prefix.')
  }

  return url
}

function unescapeXml(text) {
  return text.replace(/&(lt|gt|quot|apos|amp|#\d+|#x[0-9a-f]+);/gi, (_, entity) => {
    const named = { lt: '<', gt: '>', quot: '"', apos: "'", amp: '&' }[entity.toLowerCase()]
    return named ?? String.fromCodePoint(entity[1].toLowerCase() === 'x' ? parseInt(entity.slice(2), 16) : Number(entity.slice(1)))
  })
}

function valueOf(xml, tag) {
  const match = new RegExp(`<${tag}(?:\\s[^>]*)?>([\\s\\S]*?)</${tag}>`).exec(xml)
  return match ? unescapeXml(match[1]) : null
}

// A page of List Blobs with a delimiter: its blobs ({ name, size, lastModified }), its folders (BlobPrefix names) and the
// marker of the next page ('' after the last).
export function listingOf(xml) {
  const text = String(xml ?? '')
  const blobs = [...text.matchAll(/<Blob>([\s\S]*?)<\/Blob>/g)].map(([, body]) => ({
    name: valueOf(body, 'Name') ?? '',
    size: Number(valueOf(body, 'Content-Length')) || 0,
    lastModified: Date.parse(valueOf(body, 'Last-Modified') ?? '') || 0,
  }))
  const prefixes = [...text.matchAll(/<BlobPrefix>([\s\S]*?)<\/BlobPrefix>/g)].map(([, body]) => valueOf(body, 'Name') ?? '')
  return { blobs, prefixes, next: valueOf(text, 'NextMarker') ?? '' }
}

// The version of the Blob service's REST API; a bearer token needs 2017-11-09 or later.
const BlobVersion = '2021-12-02'

// An Azure Blob store (Recording:Store:AzureBlob): the blobs <prefix>/<case id>/<file name> of the container, read with
// the SAS (with or without its '?') or else with the bearer token of token(). Its errors never hold the SAS or the token.
export function blobStore(containerUrl, { prefix = '', sas = null, token = null, fetch: get = fetch } = {}) {
  const url = containerOf(containerUrl)
  const names = prefixOf(prefix)
  const query = String(sas ?? '').trim().replace(/^\?/, '')
  if (!query && typeof token !== 'function') {
    throw new Error('The container needs a SAS (RECORDINGS_SAS) or an Azure sign-in.')
  }

  const base = `${url.origin}${url.pathname.replace(/\/+$/, '')}`
  const folder = names.length > 0 ? `${names.join('/')}/` : ''
  const account = AccountHost.exec(url.hostname)?.[1]

  async function request(target, what) {
    const headers = { 'x-ms-version': BlobVersion }
    if (!query) {
      headers.Authorization = `Bearer ${await token()}`
    }

    const response = await get(query ? `${target}${target.includes('?') ? '&' : '?'}${query}` : target, { headers })
    if (response.status === 404) {
      throw notFound(what)
    }

    if (!response.ok) {
      const denied = response.status === 401 || response.status === 403 ? ': the SAS or the signed-in account may not read the container (Storage Blob Data Reader)' : ''
      throw new Error(`Azure Blob answered ${response.status} to ${what}${denied}.`)
    }

    return response
  }

  // The direct children of a folder of the container, every page.
  async function list(path) {
    const found = { blobs: [], prefixes: [] }
    let marker = ''
    do {
      const parameters = new URLSearchParams({ restype: 'container', comp: 'list', prefix: path, delimiter: '/', maxresults: '5000' })
      if (marker) {
        parameters.set('marker', marker)
      }

      const page = listingOf(await (await request(`${base}?${parameters}`, `the list of ${path || 'the container'}`)).text())
      found.blobs.push(...page.blobs)
      found.prefixes.push(...page.prefixes)
      marker = page.next
    } while (marker)

    return found
  }

  return {
    kind: 'blob',
    name: [`${account ?? url.host}${url.pathname.replace(/\/+$/, '')}`, ...names].join('/'),
    async check() {
      await list(folder)
    },
    async cases() {
      return (await list(folder)).prefixes
        .filter(name => name.startsWith(folder))
        .map(name => name.slice(folder.length).replace(/\/$/, ''))
        .filter(id => CaseId.test(id))
    },
    async files(caseId) {
      const path = `${folder}${caseId}/`
      return (await list(path)).blobs
        .filter(blob => blob.name.startsWith(path) && !blob.name.slice(path.length).includes('/'))
        .map(blob => ({ name: blob.name.slice(path.length), size: blob.size, lastModified: blob.lastModified }))
    },
    async open(caseId, name) {
      const path = `${folder}${caseId}/${name}`
      const response = await request(`${base}/${path.split('/').map(encodeURIComponent).join('/')}`, path)
      return Buffer.from(await response.arrayBuffer())
    },
  }
}

const execText = promisify(exec)

// The Azure CLI's answer to a token for storage (its JSON); a fixed command, through the shell so that az.cmd runs on
// Windows too.
async function azureCliAnswer() {
  return (await execText('az account get-access-token --resource https://storage.azure.com/ --output json', { windowsHide: true, timeout: 60_000 })).stdout
}

// A token of the signed-in Azure CLI for storage ({ token, expires }) from its answer.
async function azureCliTokenOf(answer) {
  let text
  try {
    text = await answer()
  } catch (error) {
    const reason = String(error.stderr || error.message || '').split(/\r?\n/).find(line => line.trim()) ?? ''
    throw new Error(`No Azure sign-in for the container: run az login, or set RECORDINGS_SAS${reason ? ` (${reason.trim()})` : ''}.`)
  }

  let parsed
  try {
    parsed = JSON.parse(text)
  } catch {
    throw new Error('az account get-access-token gave no JSON.')
  }

  if (typeof parsed?.accessToken !== 'string' || !parsed.accessToken) {
    throw new Error('az account get-access-token gave no token.')
  }

  const expires = Number(parsed.expires_on) * 1000 || Date.parse(parsed.expiresOn ?? '') || Date.now() + 10 * 60_000
  return { token: parsed.accessToken, expires }
}

// The token of the signed-in Azure CLI, asked again 5 minutes before it expires. The page reads the files of a set at
// the same time, so its requests share one run of the CLI.
export function azureCliToken(answer = azureCliAnswer) {
  let current = null
  let pending = null
  return async () => {
    if (!current || current.expires - Date.now() <= 5 * 60_000) {
      pending ??= azureCliTokenOf(answer).finally(() => {
        pending = null
      })
      current = await pending
    }

    return current.token
  }
}

// The store of --store: folder:<path> or blob:<container URL>, under the prefix; a container with the SAS of
// RECORDINGS_SAS, or else with the Azure CLI's token.
export function storeOf(text, { prefix = '', cwd = process.cwd(), env = process.env, token = null, fetch: get = fetch } = {}) {
  const match = /^(folder|blob):(.+)$/is.exec(String(text ?? '').trim())
  if (!match) {
    throw new Error('--store takes folder:<path> or blob:<container URL>.')
  }

  if (match[1].toLowerCase() === 'folder') {
    return folderStore(match[2], { prefix, cwd })
  }

  const sas = String(env.RECORDINGS_SAS ?? '').trim()
  return blobStore(match[2], { prefix, sas: sas || null, token: sas ? null : (token ?? azureCliToken()), fetch: get })
}

function listSecrets(project) {
  return execFileSync('dotnet', ['user-secrets', 'list', '--project', project], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] })
}

// The user secrets of a project, as `dotnet user-secrets list` prints them; empty when it fails, such as without the .NET
// SDK. It takes a second or two, so it runs only when a value is needed, and once for all of them.
export function userSecrets(project, list = listSecrets) {
  let listed = null
  return () => {
    if (listed === null) {
      try {
        listed = list(project)
      } catch {
        listed = ''
      }
    }

    return listed
  }
}

// The value of a secret among the lines "<name> = <value>" of the list, its name in any case as .NET reads it; null
// without one.
function secretOf(listed, name) {
  const prefix = `${name} = `.toLowerCase()
  const line = listed.split(/\r?\n/).find(item => item.toLowerCase().startsWith(prefix))
  return line?.slice(prefix.length).trim() || null
}

// The key of Testiny's API: TESTINY_API_KEY, or else the user secrets' (userSecrets); null without one.
export function keyOf({ env = process.env, secrets }) {
  return env.TESTINY_API_KEY?.trim() || secretOf(secrets(), 'Reporting:Testiny:ApiKey')
}

// The project ids of "1" or "1, 3", each once; null when any part of it is not a positive whole number.
export function projectIdsOf(value) {
  const ids = String(value ?? '').split(',').map(part => /^\s*\d+\s*$/.test(part) ? Number(part) : 0)
  return ids.every(id => id > 0 && Number.isSafeInteger(id)) ? [...new Set(ids)] : null
}

// The value of a JSON with comments and trailing commas, as .NET reads a settings file. A string is matched first, as a
// whole, so the // of a URL and a comma or a bracket of a text stay.
export function settingsJsonOf(text) {
  const keepStrings = replacement => token => token.startsWith('"') ? token : replacement
  return JSON.parse(String(text)
    .replace(/^\uFEFF/, '')
    .replace(/"(?:[^"\\]|\\.)*"|\/\/[^\r\n]*|\/\*[\s\S]*?\*\//g, keepStrings(' '))
    .replace(/"(?:[^"\\]|\\.)*"|,(?=\s*[}\]])/g, keepStrings('')))
}

// The value of a setting such as A:B:C, its names in any case and nested or joined ("A:B": { "C": … }), as .NET reads them;
// undefined without one.
function settingOf(settings, name) {
  if (settings === null || typeof settings !== 'object') {
    return undefined
  }

  for (const [key, value] of Object.entries(settings)) {
    const found = key.toLowerCase() === name.toLowerCase()
      ? value
      : name.toLowerCase().startsWith(`${key.toLowerCase()}:`) ? settingOf(value, name.slice(key.length + 1)) : undefined
    if (found !== undefined) {
      return found
    }
  }

  return undefined
}

// The projects that the testsettings*.json files of a folder name, each once: testsettings.json first, then the others by
// their names. A file that is no JSON names none; the tests report what is wrong with it.
export async function settingsProjects(folder) {
  const main = 'testsettings.json'
  const names = (await entriesOf(folder))
    .filter(entry => entry.isFile() && /^testsettings(\..+)?\.json$/.test(entry.name))
    .map(entry => entry.name)
    .sort((left, right) => (right === main) - (left === main) || left.localeCompare(right, 'en'))
  const ids = []
  for (const name of names) {
    try {
      ids.push(...(projectIdsOf(settingOf(settingsJsonOf(await readFile(join(folder, name), 'utf8')), 'Reporting:Testiny:ProjectId')) ?? []))
    } catch {
      // no JSON
    }
  }

  return [...new Set(ids)]
}

// The projects the helper was told of, from the first source that names any: --project (option), TESTINY_PROJECT_ID, the
// user secrets (userSecrets) and the settings files of the folder. The first two are typed for the helper, so a mistake
// in them is an error.
export async function projectsOf({ option = null, env = process.env, secrets, folder }) {
  for (const [name, value] of [['--project', option], ['TESTINY_PROJECT_ID', env.TESTINY_PROJECT_ID]]) {
    if (value?.trim()) {
      const ids = projectIdsOf(value)
      if (!ids) {
        throw new Error(`${name} takes project ids, positive whole numbers separated by commas, such as 1 or 1,3.`)
      }

      return ids
    }
  }

  return projectIdsOf(secretOf(secrets(), 'Reporting:Testiny:ProjectId')) ?? settingsProjects(folder)
}

// An answer of Testiny's API. A refusal is an error with its status and without its text, which may quote the key.
async function testiny({ key, fetch: get = fetch }, method, path, body) {
  let response
  try {
    response = await get(Api + path, {
      method,
      headers: { 'X-Api-Key': key, Accept: 'application/json', ...(body ? { 'Content-Type': 'application/json' } : {}) },
      body: body ? JSON.stringify(body) : undefined,
    })
  } catch (error) {
    throw new Error(`Testiny gave no answer to ${method} ${path} (${error.cause?.code ?? error.message})`)
  }

  if (!response.ok) {
    throw Object.assign(new Error(`Testiny answered ${response.status} to ${method} ${path}`), { status: response.status })
  }

  return response
}

// The JSON of an answer. The error of a parser quotes the text it could not read, so it is not passed on.
async function testinyJson(source, method, path, body) {
  const response = await testiny(source, method, path, body)
  try {
    return await response.json()
  } catch {
    throw new Error(`Testiny gave no JSON to ${method} ${path}`)
  }
}

// What the page is told of the projects: every one of the account, or, when Testiny refuses that list to the key (403),
// those the helper was told of that the key may read, in their order.
async function testinyStatus(source) {
  // The page shows an error's text, so an answer without the projects is an error that says so.
  const shown = (items, asked) => {
    if (!Array.isArray(items) || !items.every(item => Number.isInteger(item?.id))) {
      throw new Error(`Testiny gave no projects to ${asked}`)
    }

    return items.map(item => ({ id: item.id, key: item.project_key, name: item.name }))
  }

  try {
    return { ok: true, projects: shown((await testinyJson(source, 'POST', 'project/find', {}))?.data, 'POST project/find') }
  } catch (error) {
    if (error.status !== 403) {
      throw error
    }
  }

  const ids = [...new Set(source.projects ?? [])]
  const projects = []
  for (const id of ids) {
    try {
      projects.push(...shown([await testinyJson(source, 'GET', `project/${id}`)], `GET project/${id}`))
    } catch (error) {
      // 403: the key may not read this project; 404: there is no such project.
      if (error.status !== 403 && error.status !== 404) {
        throw error
      }
    }
  }

  if (projects.length === 0) {
    throw new Error(`The Testiny key may not list the projects, and ${ids.length > 0 ? `it can read none of those the helper was told of (${ids.join(', ')})` : 'the helper was told of none'}. Give the key the right to read projects, or start the helper with --project <id>, a project that the key may read.`)
  }

  return { ok: true, named: true, projects }
}

// The headers of a recording's file, of Testiny or of a store: a download of bytes, never a document of the helper's
// origin (an attachment may be anyone's HTML); the player reads it with fetch(…).blob().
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

async function serveTestiny(source, url, response) {
  const project = Number(url.searchParams.get('project'))
  if (url.pathname === '/testiny/status') {
    return json(response, await testinyStatus(source))
  }

  const raw = /^\/testiny\/raw\/(\d+)\/([A-Za-z0-9_-]+)$/.exec(url.pathname)
  if (raw) {
    const file = await testiny(source, 'GET', `blob/raw/${raw[1]}/${raw[2]}`)
    // Read before the answer starts: an error after its head could not be answered and would end the helper.
    const body = Buffer.from(await file.arrayBuffer())
    response.writeHead(200, RawHeaders)
    return response.end(body)
  }

  if (!Number.isInteger(project) || project < 1) {
    return json(response, { error: 'project is not a project id' }, 400)
  }

  if (url.pathname === '/testiny/cases') {
    const id = caseIdOf(url.searchParams.get('q'))
    const text = (url.searchParams.get('q') ?? '').trim()
    const filter = id ? { project_id: project } : { project_id: project, ...(text ? { title: { op: 'like', value: `%${text}%` } } : {}) }
    const found = await testinyJson(source, 'POST', 'testcase/find', { ...(id ? { ids: [id] } : {}), filter, pagination: { limit: 50 } })
    return json(response, found.data.map(item => ({ id: item.id, title: item.title })))
  }

  if (url.pathname === '/testiny/sets') {
    const id = Number(url.searchParams.get('case'))
    if (!Number.isInteger(id) || id < 1) {
      return json(response, { error: 'case is not a case id' }, 400)
    }

    const blobs = await everyPage(async (offset, limit) => (await testinyJson(source, 'POST', 'blob/find', {
      filter: { project_id: project, filename: { op: 'like', value: `case-${id}-%` } },
      order: [{ column: 'id', order: 'desc' }],
      pagination: { offset, limit },
    })).data)
    return json(response, setsOf(blobs))
  }

  return json(response, { error: 'not found' }, 404)
}

// The URL-decoded text, or null when it is not one, such as %E0%A4%A.
function decoded(part) {
  try {
    return decodeURIComponent(part)
  } catch {
    return null
  }
}

async function serveStore(store, url, response) {
  if (url.pathname === '/store/cases') {
    return json(response, await storeCases(store, url.searchParams.get('q')))
  }

  if (url.pathname === '/store/sets') {
    const id = (url.searchParams.get('case') ?? '').trim()
    if (!CaseId.test(id)) {
      return json(response, { error: 'case is not a case id' }, 400)
    }

    return json(response, completeSetsOf(id, await store.files(id)))
  }

  const raw = /^\/store\/raw\/([^/]+)\/([^/]+)$/.exec(url.pathname)
  if (raw) {
    const [id, name] = [decoded(raw[1]), decoded(raw[2])]
    if (!CaseId.test(id ?? '') || !storeFileOf(name, id)) {
      return json(response, { error: 'not a file of a recording set of the case' }, 400)
    }

    const body = await store.open(id, name)
    response.writeHead(200, RawHeaders)
    return response.end(body)
  }

  return json(response, { error: 'not found' }, 404)
}

async function serveFile(root, url, response) {
  let path = decoded(url.pathname)
  if (path === null) {
    return send(response, 400, 'text/plain', 'Not a path')
  }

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

// What the page is told of the source: Testiny, or the kind and name of the store; never a key, a SAS or a token.
export function sourceAnswer(source) {
  return source.kind === 'testiny' ? { kind: 'testiny' } : { kind: source.store.kind, name: source.store.name }
}

// The helper's server: the page from root, and the reads of its source, { kind: 'testiny', key, projects, fetch }, where
// projects are the ids the helper was told of (none by default), or { kind: 'store', store } (folderStore, blobStore). It
// answers only GET, and only to a Host of localhost or 127.0.0.1 on the port it listens on.
export function createHelper({ root, source }) {
  return createServer(async (request, response) => {
    const port = request.socket.localPort
    if (!isLocalHost(request.headers.host, port)) {
      return send(response, 403, 'text/plain', 'Only localhost')
    }

    if (request.method !== 'GET') {
      return send(response, 405, 'text/plain', 'GET only')
    }

    // A path such as // is no URL, and an error here, outside the try, would end the helper.
    const origin = `http://localhost:${port}`
    if (!URL.canParse(request.url, origin)) {
      return send(response, 400, 'text/plain', 'Not a path')
    }

    const url = new URL(request.url, origin)
    try {
      if (url.pathname === '/source') {
        return json(response, sourceAnswer(source))
      }

      if (url.pathname.startsWith('/testiny/') || url.pathname.startsWith('/store/')) {
        const testinyPath = url.pathname.startsWith('/testiny/')
        if (testinyPath !== (source.kind === 'testiny')) {
          return json(response, { error: 'not the source of this helper' }, 404)
        }

        return testinyPath ? await serveTestiny(source, url, response) : await serveStore(source.store, url, response)
      }

      return await serveFile(root, url, response)
    } catch (error) {
      if (error.code === 'ENOENT') {
        return json(response, { error: 'not found' }, 404)
      }

      // An error may quote the key, such as fetch's about a key that no header can hold.
      return json(response, { error: source.key ? error.message.replaceAll(source.key, '<key>') : error.message }, 502)
    }
  })
}

// The options of the command line by their names; an empty value is as if the option was not given. An error names an
// option, but never quotes a value: a container's URL may hold a SAS by mistake.
export function optionsOf(args) {
  const options = {}
  for (let index = 0; index < args.length; index += 2) {
    const [name, value] = [args[index], args[index + 1]]
    if (!Options.includes(name)) {
      const what = name.startsWith('--') ? `${name.split('=')[0]} is not an option in the form <name> <value>.` : 'An argument belongs to no option.'
      throw new Error(`${what} The options are ${Options.join(', ')}. In PowerShell, quote the separator of npm: npm run player '--' --project <id>.`)
    }

    if (value === undefined || value.startsWith('--')) {
      throw new Error(`${name} needs a value.`)
    }

    if (name in options) {
      throw new Error(`${name} is given more than once.`)
    }

    options[name] = value || undefined
  }

  return options
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const site = resolve(dirname(fileURLToPath(import.meta.url)), '..')
  const root = join(site, 'public')
  let options
  let source
  try {
    options = optionsOf(process.argv.slice(2))
    if (options['--store']) {
      // npm runs a script in the package's folder; INIT_CWD is where it was run.
      const store = storeOf(options['--store'], { prefix: options['--prefix'] ?? '', cwd: process.env.INIT_CWD || process.cwd() })
      await store.check()
      source = { kind: 'store', store }
    } else {
      const folder = options['--secrets-project'] ?? resolve(site, '../../src/Platform/UI.Admin.AutomationTests/src')
      const secrets = userSecrets(folder)
      const projects = await projectsOf({ option: options['--project'] ?? null, secrets, folder })
      const key = keyOf({ secrets })
      if (!key) {
        throw new Error('No Testiny API key: set TESTINY_API_KEY, or Reporting:Testiny:ApiKey in the user secrets of --secrets-project.')
      }

      source = { kind: 'testiny', key, projects }
    }
  } catch (error) {
    console.error(error.message)
    process.exit(1)
  }

  const named = source.kind === 'testiny' ? 'Testiny' : `the ${source.store.kind === 'folder' ? 'folder' : 'container'} ${source.store.name}`
  const port = Number(options['--port'] ?? '4180')
  createHelper({ root, source }).listen(port, '127.0.0.1', () => {
    console.log(`The recording player with ${named}: http://localhost:${port}/tools/recording-player/`)
  })
}
