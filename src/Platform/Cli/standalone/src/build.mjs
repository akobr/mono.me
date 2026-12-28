// Builds sform for one system, without .NET on the machine it runs on: the archive of a release, and its folder.
//   node src/build.mjs [--rid <runtime id>] [--version <version>]
// Without --rid, the build of this machine. Out: .artifacts/sform-standalone/<runtime id>/ and archives/.
import { chmodSync, cpSync, mkdirSync, readdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { parseArgs } from 'node:util';
import { noticesFile, toNotices } from './notices.mjs';
import { toReleaseConfig } from './release-config.mjs';
import { archiveOf, currentTarget, executableOf, targetOf } from './targets.mjs';
import { isVersion, outputRoot, pack, readVersion, repositoryRoot, run } from './tools.mjs';

const { values } = parseArgs({ options: { rid: { type: 'string' }, version: { type: 'string' } } });
const target = values.rid ? targetOf(values.rid) : currentTarget();
const version = values.version ?? readVersion();

if (!isVersion(version)) {
  throw new Error(`'${version}' is no version.`);
}

const folder = join(outputRoot, target.rid);
const archives = join(outputRoot, 'archives');
rmSync(folder, { recursive: true, force: true });
mkdirSync(archives, { recursive: true });

run('dotnet', [
  'publish', join(repositoryRoot, 'src/Platform/Cli/src/Cli.csproj'),
  '-c', 'Release', '-r', target.rid, '-p:SformStandalone=true', '-p:ContinuousIntegrationBuild=true', '-o', folder,
], { stdio: ['ignore', 'inherit', 'inherit'] });

const executable = executableOf(target);
renameSync(join(folder, target.os === 'win32' ? '42.Platform.Cli.exe' : '42.Platform.Cli'), join(folder, executable));

const configFile = join(folder, 'app.config.json');
writeFileSync(configFile, `${JSON.stringify(toReleaseConfig(readJson(configFile)), null, 2)}\n`);

// The dependencies as the executable holds them, and where NuGet keeps the packages of this build.
const intermediate = join(repositoryRoot, 'src/Platform/Cli/src/obj');
const dependencies = readJson(join(intermediate, 'Release/net10.0', target.rid, '42.Platform.Cli.deps.json'));
writeFileSync(join(folder, noticesFile), toNotices(dependencies, Object.keys(readJson(join(intermediate, 'project.assets.json')).packageFolders)));

for (const name of ['LICENSE', 'THIRD-PARTY-NOTICES.md']) {
  cpSync(join(repositoryRoot, name), join(folder, name));
}

// Anything else is a file that no longer fits into the executable: a library the archive must not leave out, or litter.
const names = readdirSync(folder).sort();
const expected = ['LICENSE', 'THIRD-PARTY-NOTICES.md', noticesFile, 'app.config.json', 'dotnet', executable].sort();

if (names.join() !== expected.join() || readdirSync(join(folder, 'dotnet')).length !== 2) {
  throw new Error(`The build has the files ${names.join(', ')}, and ${expected.join(', ')} are expected.`);
}

if (process.platform !== 'win32') {
  chmodSync(join(folder, executable), 0o755);
}

const archive = join(archives, archiveOf(target, version));
rmSync(archive, { force: true });
pack(archive, folder, names);
console.log(`${executable} ${version} for ${target.rid}: ${archive}`);

function readJson(file) {
  return JSON.parse(readFileSync(file, 'utf8').replace(/^\uFEFF/, ''));
}
