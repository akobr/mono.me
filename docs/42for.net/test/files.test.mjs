// The files of a drop, with those of its folders as the browser gives them.
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { droppedItems } from '../public/tools/recording-player/files.js'
import { groupFiles } from '../public/tools/recording-player/recording-set.js'

const file = name => ({ isFile: true, name, file: resolve => resolve({ name }) })

// A folder that gives its entries in batches, an empty one at the end.
const folder = (name, ...batches) => ({
  isDirectory: true,
  name,
  createReader() {
    const left = [...batches, []]
    return { readEntries: resolve => resolve(left.shift()) }
  },
})
const dropOf = (...entries) => ({ items: entries.map(entry => ({ kind: 'file', webkitGetAsEntry: () => entry })), files: [] })
const pathsOf = items => items.map(({ folder: path, name }) => [path, name].filter(Boolean).join('/'))

test('every file of a dropped run comes with its folder, which holds its set together', async () => {
  const attempt = name => folder(name, [file('recording.webm')], [file('timeline.json'), file('recording.vtt')])
  const items = await droppedItems(dropOf(folder('run', [folder('First', [attempt('attempt-1')])], [folder('Second', [attempt('attempt-1')])]), file('notes.txt')))
  assert.deepEqual(pathsOf(items), [
    ...['First', 'Second'].flatMap(test => ['recording.webm', 'timeline.json', 'recording.vtt'].map(name => `run/${test}/attempt-1/${name}`)),
    'notes.txt',
  ])
  assert.deepEqual(groupFiles(items).map(set => set.base), ['run/Second/attempt-1/recording', 'run/First/attempt-1/recording'])
})

test('a wrong drop is not read to its bottom', async () => {
  const deep = names => (names.length === 0 ? file('deep.webm') : folder(names[0], [file(`${names[0]}.webm`), deep(names.slice(1))]))
  assert.deepEqual(pathsOf(await droppedItems(dropOf(deep(['1', '2', '3', '4', '5', '6'])))).map(path => path.split('/').at(-1)), ['1.webm', '2.webm', '3.webm', '4.webm', '5.webm'])
})

test('a folder with more files than a run has is not read to its end', async () => {
  let asked = 0
  const endless = { isDirectory: true, name: 'all', createReader: () => ({ readEntries: resolve => resolve(asked++ < 200 ? Array.from({ length: 100 }, (_, index) => file(`${asked}-${index}.webm`)) : []) }) }
  assert.equal((await droppedItems(dropOf(endless))).length, 5000)
  assert.equal(asked, 50)
})

test('files without folders are the files of the drop', async () => {
  const files = [{ name: 'recording.webm' }]
  assert.deepEqual(await droppedItems({ items: [{ kind: 'file', webkitGetAsEntry: () => null }], files }), [{ name: 'recording.webm', folder: '', file: files[0] }])
})
