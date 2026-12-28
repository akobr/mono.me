import { spawnSync } from 'node:child_process';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

export const repositoryRoot = fileURLToPath(new URL('../../../../../', import.meta.url));

// Everything the scripts write, ignored by git.
export const outputRoot = join(repositoryRoot, '.artifacts', 'sform-standalone');

// Runs a program to its end and gives its standard output; what it says otherwise goes to the terminal.
export function run(program, args, options = {}) {
  const result = spawnSync(program, args, { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024, stdio: ['ignore', 'pipe', 'inherit'], ...options });

  if (result.error) {
    throw result.error;
  }

  if (result.status !== 0) {
    throw new Error(`${program} ${args.join(' ')} ended with ${result.status ?? result.signal}.\n${result.stdout ?? ''}`);
  }

  return result.stdout;
}

// npm is a batch file on Windows, which Node starts only through its script.
export function npm(args, options) {
  return process.platform === 'win32'
    ? run(process.execPath, [join(process.execPath, '..', 'node_modules', 'npm', 'bin', 'npm-cli.js'), ...args], options)
    : run('npm', args, options);
}

// The tar of Windows (bsdtar), which also reads and writes zip; Git for Windows has another one on the PATH.
const windowsTar = join(process.env.SystemRoot ?? 'C:\\Windows', 'System32', 'tar.exe');

export function pack(archive, folder, names) {
  if (archive.endsWith('.zip') && process.platform !== 'win32') {
    run('zip', ['-q', '-r', '-X', archive, ...names], { cwd: folder });
  } else if (archive.endsWith('.zip')) {
    run(windowsTar, ['-a', '-c', '-f', archive, '-C', folder, ...names]);
  } else {
    // macOS would add the extended attributes of a file as a second one.
    run(process.platform === 'win32' ? windowsTar : 'tar', ['-czf', archive, '-C', folder, ...names], { env: { ...process.env, COPYFILE_DISABLE: '1' } });
  }
}

export function unpack(archive, folder) {
  if (process.platform === 'win32') {
    run(windowsTar, ['-xf', archive, '-C', folder]);
  } else if (archive.endsWith('.zip')) {
    run('unzip', ['-q', archive, '-d', folder]);
  } else {
    run('tar', ['-xzf', archive, '-C', folder]);
  }
}

// The version of the CLI as npm writes it, which the archives, the packages and the release have in common.
export function readVersion() {
  const version = run('dotnet', ['msbuild', '-restore', join(repositoryRoot, 'src/Platform/Cli/src/Cli.csproj'), '-t:GetBuildVersion', '-getProperty:NpmPackageVersion']).trim();

  if (!isVersion(version)) {
    throw new Error(`The versioning gave no version of sform, but '${version}'.`);
  }

  return version;
}

// A version of Semantic Versioning without build metadata, which npm drops.
export function isVersion(value) {
  return /^(0|[1-9]\d*)(\.(0|[1-9]\d*)){2}(-(0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*)(\.(0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*))*)?$/.test(value ?? '');
}
