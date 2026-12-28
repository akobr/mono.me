// Writes SHA256SUMS over the archives of a folder, in the format that sha256sum -c and shasum -a 256 -c read.
//   node src/checksums.mjs [--folder <folder>]
import { createHash } from 'node:crypto';
import { readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { parseArgs } from 'node:util';
import { outputRoot } from './tools.mjs';

export const checksumsFile = 'SHA256SUMS';

export function writeChecksums(folder) {
  const names = readdirSync(folder).filter((name) => name.startsWith('sform-') && (name.endsWith('.zip') || name.endsWith('.tar.gz'))).sort();

  if (names.length === 0) {
    throw new Error(`There is no archive in ${folder}.`);
  }

  const lines = names.map((name) => `${createHash('sha256').update(readFileSync(join(folder, name))).digest('hex')}  ${name}\n`);
  writeFileSync(join(folder, checksumsFile), lines.join(''));
  return names;
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
  const { values } = parseArgs({ options: { folder: { type: 'string', default: join(outputRoot, 'archives') } } });
  console.log(`${checksumsFile}: ${writeChecksums(values.folder).join(', ')}`);
}
