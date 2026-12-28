// The files a viewer drops on the page: files as they are, and those of folders with their folder's path.

// Folders of a dropped run: deep enough for <run>/<class>/<method>/attempt-n, bounded for a wrong drop.
const MaxDepth = 5
const MaxFiles = 5000

export const hasFiles = event => Array.from(event.dataTransfer?.types ?? []).includes('Files')

// The files of a file picker or a drop without folders.
export const itemsOf = files => Array.from(files ?? []).map(file => ({ name: file.name, folder: '', file }))

export async function droppedItems(transfer) {
  const entries = Array.from(transfer.items ?? [])
    .filter(item => item.kind === 'file')
    .map(item => item.webkitGetAsEntry?.())
    .filter(Boolean)
  if (entries.length === 0) {
    return itemsOf(transfer.files)
  }

  const items = []
  for (const entry of entries) {
    await collect(entry, '', items, 0)
  }

  return items
}

async function collect(entry, folder, items, depth) {
  if (items.length >= MaxFiles) {
    return
  }

  if (entry.isFile) {
    const file = await new Promise((resolve, reject) => entry.file(resolve, reject))
    items.push({ name: file.name, folder, file })
    return
  }

  if (!entry.isDirectory || depth >= MaxDepth) {
    return
  }

  const path = folder ? `${folder}/${entry.name}` : entry.name
  const reader = entry.createReader()
  while (items.length < MaxFiles) {
    const batch = await new Promise((resolve, reject) => reader.readEntries(resolve, reject))
    if (batch.length === 0) {
      break
    }

    for (const child of batch) {
      await collect(child, path, items, depth + 1)
    }
  }
}
