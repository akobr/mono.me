// Packs the npm packages out of the archives: one package per build, and @42for.net/sform, which has them as optional
// dependencies of exactly its version and starts the one that npm installed.
//   node src/npm.mjs --version <version> [--partial]
// In: .artifacts/sform-standalone/archives. Out: npm/<package>/ and npm/*.tgz. Every build has to be there, or with
// --partial the launcher still names all six, for a trial with the builds at hand.
import { cpSync, existsSync, mkdirSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { parseArgs } from 'node:util';
import { archiveOf, executableOf, launcherName, packageOf, targets } from './targets.mjs';
import { isVersion, npm, outputRoot, repositoryRoot, unpack } from './tools.mjs';

const launcherFolder = fileURLToPath(new URL('./launcher/', import.meta.url));

export function launcherManifest(version) {
  return {
    ...JSON.parse(readFileSync(join(launcherFolder, 'package.json'), 'utf8')),
    version,
    optionalDependencies: Object.fromEntries(targets.map((target) => [packageOf(target), version])),
  };
}

// No bin: npm would link it next to the one of the launcher.
export function targetManifest(target, version) {
  const { license, author, homepage, repository } = launcherManifest(version);

  return {
    name: packageOf(target),
    version,
    description: `sform for ${target.os} ${target.cpu}, installed by ${launcherName}.`,
    license,
    author,
    homepage,
    repository,
    os: [target.os],
    cpu: [target.cpu],
    ...(target.libc ? { libc: [target.libc] } : {}),
    preferUnplugged: true,
  };
}

function writeManifest(folder, manifest) {
  writeFileSync(join(folder, 'package.json'), `${JSON.stringify(manifest, null, 2)}\n`);
}

function packTarget(target, version, archives, output) {
  const folder = join(output, `sform-${target.os}-${target.cpu}`);
  mkdirSync(folder, { recursive: true });
  unpack(join(archives, archiveOf(target, version)), folder);

  if (target.os !== 'win32' && (statSync(join(folder, executableOf(target))).mode & 0o111) === 0) {
    throw new Error(`${executableOf(target)} for ${target.rid} has no execute bit here; pack the npm packages on Linux or macOS.`);
  }

  writeManifest(folder, targetManifest(target, version));
  writeFileSync(join(folder, 'README.md'), `# ${packageOf(target)}\n\nThe program of [${launcherName}](https://www.npmjs.com/package/${launcherName}) for ${target.os} ${target.cpu}. Install that package.\n`);
  npm(['pack', folder, '--pack-destination', output, '--silent']);
}

function packLauncher(version, output) {
  const folder = join(output, 'sform');
  cpSync(launcherFolder, folder, { recursive: true });
  cpSync(join(repositoryRoot, 'LICENSE'), join(folder, 'LICENSE'));
  writeManifest(folder, launcherManifest(version));
  npm(['pack', folder, '--pack-destination', output, '--silent']);
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
  const { values } = parseArgs({ options: { version: { type: 'string' }, partial: { type: 'boolean', default: false } } });
  const archives = join(outputRoot, 'archives');
  const output = join(outputRoot, 'npm');

  if (!isVersion(values.version)) {
    throw new Error('--version <version> is the one of the archives.');
  }

  const [present, missing] = [true, false].map((is) => targets.filter((target) => existsSync(join(archives, archiveOf(target, values.version))) === is));

  if (missing.length > 0 && !values.partial) {
    throw new Error(`${archives} has no ${missing.map((target) => archiveOf(target, values.version)).join(', ')}.`);
  }

  rmSync(output, { recursive: true, force: true });
  mkdirSync(output, { recursive: true });
  present.forEach((target) => packTarget(target, values.version, archives, output));
  packLauncher(values.version, output);
  console.log(`${present.length + 1} packages of ${values.version}: ${output}`);
}
