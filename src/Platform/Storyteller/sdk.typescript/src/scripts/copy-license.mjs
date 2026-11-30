// Copies the repository's LICENSE into the package folder before `npm pack` and `npm publish` (the `prepack` script),
// so the tarball carries the license text: npm always packs a LICENSE file of the package root. The copy is git-ignored.
// Plain Node, no dependencies.
import { copyFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..')
copyFileSync(resolve(root, '../../../../../LICENSE'), resolve(root, 'LICENSE'))
