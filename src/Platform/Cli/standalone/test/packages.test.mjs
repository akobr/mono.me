import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { checksumsFile, writeChecksums } from '../src/checksums.mjs';
import { launcherManifest, targetManifest } from '../src/npm.mjs';
import { toNotices } from '../src/notices.mjs';
import { releaseBaseUrl, toReleaseConfig } from '../src/release-config.mjs';
import { archiveOf, currentTarget, executableOf, packageOf, targetOf, targets } from '../src/targets.mjs';
import { isVersion, pack, repositoryRoot, unpack } from '../src/tools.mjs';

const version = '1.2.3-alpha.g0123abc';

test('every build has an archive, a package and an executable of its own', () => {
  assert.deepEqual(targets.map((target) => target.rid), ['win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64']);
  assert.equal(new Set(targets.map(packageOf)).size, 6);
  assert.equal(archiveOf(targetOf('win-x64'), version), `sform-${version}-win-x64.zip`);
  assert.equal(archiveOf(targetOf('osx-arm64'), version), `sform-${version}-osx-arm64.tar.gz`);
  assert.equal(executableOf(targetOf('win-arm64')), 'sform.exe');
  assert.equal(executableOf(targetOf('linux-x64')), 'sform');
  assert.throws(() => targetOf('linux-musl-x64'), /There is no build for 'linux-musl-x64'/);
  assert.equal(currentTarget().os, process.platform);
});

test('the package of a build names its system, and has no bin that npm would link', () => {
  assert.deepEqual(targetManifest(targetOf('linux-arm64'), version), {
    name: '@42for.net/sform-linux-arm64',
    version,
    description: 'sform for linux arm64, installed by @42for.net/sform.',
    license: 'MIT',
    author: 'Ales Kobr',
    homepage: 'https://42for.net/cli/sform',
    repository: { type: 'git', url: 'git+https://github.com/akobr/mono.me.git', directory: 'src/Platform/Cli/standalone' },
    os: ['linux'],
    cpu: ['arm64'],
    libc: ['glibc'],
    preferUnplugged: true,
  });
  assert.equal(targetManifest(targetOf('win-x64'), version).libc, undefined);
});

test('the launcher depends on exactly its version of every build', () => {
  const manifest = launcherManifest(version);

  assert.equal(manifest.name, '@42for.net/sform');
  assert.equal(manifest.version, version);
  assert.deepEqual(manifest.bin, { sform: 'sform.js' });
  assert.equal(manifest.scripts, undefined);
  assert.equal(manifest.dependencies, undefined);
  assert.deepEqual(manifest.optionalDependencies, Object.fromEntries(targets.map((target) => [packageOf(target), version])));
});

test('a release talks to the hosted platform, which names its own sign-in', () => {
  const config = JSON.parse(readFileSync(join(repositoryRoot, 'src/Platform/Cli/src/app.config.json'), 'utf8').replace(/^\uFEFF/, ''));
  const release = toReleaseConfig(config);

  assert.equal(release.general.baseUrl, releaseBaseUrl);
  assert.equal(release.general.userAgent, config.general.userAgent);
  assert.equal('authentication' in release, false);
  assert.deepEqual(release.logging, config.logging);
  assert.throws(() => toReleaseConfig({ general: {} }), /no general\.baseUrl/);
});

test('a version is one of npm', () => {
  assert.ok(isVersion('0.8.218') && isVersion('0.8.218-alpha') && isVersion('0.8.218-alpha.g0123abc') && isVersion('1.0.0-0.x-y') && isVersion(version));
  assert.ok(!isVersion('0.8.218-alpha+abc') && !isVersion('v1.2.3') && !isVersion('') && !isVersion(undefined));
  assert.ok(!isVersion('1.2.3-..') && !isVersion('1.2.3-alpha.') && !isVersion('1.2.3-') && !isVersion('1.2.3-01') && !isVersion('1.02.3'));
});

test('SHA256SUMS lists the archives, and a packed file comes out as it went in', () => {
  const folder = mkdtempSync(join(tmpdir(), 'sform-packages-'));

  try {
    writeFileSync(join(folder, 'sform'), 'program');
    const names = ['linux-x64', ...(process.platform === 'win32' ? ['win-x64'] : [])].map((rid) => archiveOf(targetOf(rid), version));
    names.forEach((name) => pack(join(folder, name), folder, ['sform']));

    assert.deepEqual(writeChecksums(folder), names);
    const lines = names.map((name) => `${createHash('sha256').update(readFileSync(join(folder, name))).digest('hex')}  ${name}\n`);
    assert.equal(readFileSync(join(folder, checksumsFile), 'utf8'), lines.join(''));

    for (const name of names) {
      rmSync(join(folder, 'sform'));
      unpack(join(folder, name), folder);
      assert.equal(readFileSync(join(folder, 'sform'), 'utf8'), 'program');
    }
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
});

test('a folder without an archive has no checksums', () => {
  const folder = mkdtempSync(join(tmpdir(), 'sform-packages-'));

  try {
    assert.throws(() => writeChecksums(folder), /There is no archive/);
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
});

test('the notices name every package with its license, and hold each text once', () => {
  const root = mkdtempSync(join(tmpdir(), 'sform-notices-'));
  const add = (path, metadata, files = {}) => {
    mkdirSync(join(root, path), { recursive: true });
    Object.entries({ 'x.nuspec': `<package><metadata><authors>Ada</authors>${metadata}</metadata></package>`, ...files }).forEach(([name, text]) => writeFileSync(join(root, path, name), text));
    return { type: 'package', path };
  };

  try {
    const libraries = {
      'My.Project/1.0.0': { type: 'project' },
      'runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.0': { type: 'runtimepack' },
      'B/2.0.0': add('b/2.0.0', '<license type="expression">Apache-2.0</license><copyright>© B &amp; friends</copyright>', { 'NOTICE.txt': 'the notice', 'icon.png': '' }),
      'a/1.0.0': add('a/1.0.0', '<license type="expression">MIT</license>', { 'NOTICE.txt': 'the notice\r\n' }),
      'C/1.0.0': add('c/1.0.0', '<licenseUrl>https://github.com/tomakita/Colorful.Console/blob/master/LICENSE.md</licenseUrl>'),
    };

    const notices = toNotices({ libraries }, [join(root, 'none'), root]);

    assert.match(notices, /\na 1\.0\.0\n {2}MIT\n {2}By Ada\n\nB 2\.0\.0\n {2}Apache-2\.0\n {2}© B & friends\n\nC 1\.0\.0\n {2}MIT\n {2}Copyright \(c\) 2015 Tom Akita\n/);
    assert.match(notices, /a 1\.0\.0 \(NOTICE\.txt\)\nB 2\.0\.0 \(NOTICE\.txt\)\n-+\n\nthe notice\n$/);
    assert.equal(notices.split('Permission is hereby granted').length, 2);
    assert.equal(notices.split('TERMS AND CONDITIONS FOR USE').length, 2);
    assert.ok(!notices.includes('Redistribution and use') && !notices.includes('My.Project') && !notices.includes('runtimepack'));

    libraries['D/1.0.0'] = add('d/1.0.0', '<license type="expression">GPL-3.0-only</license>');
    assert.throws(() => toNotices({ libraries }, [root]), /The license of D 1\.0\.0 is 'GPL-3\.0-only'/);
    assert.throws(() => toNotices({ libraries: { 'E/1.0.0': { type: 'package', path: 'e/1.0.0' } } }, [root]), /E\/1\.0\.0 is not in/);
    assert.throws(() => toNotices({ libraries: {} }, [root]), /no package/);
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});
