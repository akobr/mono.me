// The six builds of sform that need no .NET. The npm fields (os, cpu, libc) are the ones npm compares with the machine,
// so that it installs the package of one build only.
export const targets = [
  { rid: 'win-x64', os: 'win32', cpu: 'x64' },
  { rid: 'win-arm64', os: 'win32', cpu: 'arm64' },
  // The runtime of .NET links glibc; Alpine and other musl systems have no build.
  { rid: 'linux-x64', os: 'linux', cpu: 'x64', libc: 'glibc' },
  { rid: 'linux-arm64', os: 'linux', cpu: 'arm64', libc: 'glibc' },
  { rid: 'osx-x64', os: 'darwin', cpu: 'x64' },
  { rid: 'osx-arm64', os: 'darwin', cpu: 'arm64' },
];

export const launcherName = '@42for.net/sform';

export function targetOf(rid) {
  const target = targets.find((candidate) => candidate.rid === rid);

  if (!target) {
    throw new Error(`There is no build for '${rid}'; the builds are ${targets.map((candidate) => candidate.rid).join(', ')}.`);
  }

  return target;
}

// The build that runs on this machine.
export function currentTarget() {
  const target = targets.find((candidate) => candidate.os === process.platform && candidate.cpu === process.arch);

  if (!target) {
    throw new Error(`There is no build for ${process.platform} ${process.arch}.`);
  }

  return target;
}

export function executableOf(target) {
  return target.os === 'win32' ? 'sform.exe' : 'sform';
}

// .tar.gz keeps the execute bit, which a zip archive loses in many tools.
export function archiveOf(target, version) {
  return `sform-${version}-${target.rid}${target.os === 'win32' ? '.zip' : '.tar.gz'}`;
}

export function packageOf(target) {
  return `${launcherName}-${target.os}-${target.cpu}`;
}
