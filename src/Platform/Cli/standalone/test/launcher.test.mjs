import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { once } from 'node:events';
import { copyFileSync, cpSync, linkSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { after, before, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { launcherManifest } from '../src/npm.mjs';
import { currentTarget, executableOf, packageOf } from '../src/targets.mjs';

// The launcher in a node_modules, with Node itself as the sform of this machine: it takes any script to play one.
const work = mkdtempSync(join(tmpdir(), 'sform-launcher-'));
const scope = join(work, 'node_modules', '@42for.net');
const launcher = join(scope, 'sform', 'sform.js');
const target = currentTarget();
const program = join(work, 'node_modules', packageOf(target), executableOf(target));

before(() => {
  mkdirSync(join(program, '..'), { recursive: true });
  cpSync(fileURLToPath(new URL('../src/launcher/', import.meta.url)), join(scope, 'sform'), { recursive: true });
  writeFileSync(join(scope, 'sform', 'package.json'), JSON.stringify(launcherManifest('1.2.3')));

  try {
    linkSync(process.execPath, program);
  } catch {
    copyFileSync(process.execPath, program);
  }
});

after(() => rmSync(work, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }));

async function launch(args, { input = '', onReady } = {}) {
  const child = spawn(process.execPath, [launcher, ...args], { cwd: work });
  let output = '';
  let error = '';
  child.stdout.setEncoding('utf8').on('data', (chunk) => {
    output += chunk;

    if (chunk.includes('ready')) {
      onReady?.(child);
    }
  });
  child.stderr.setEncoding('utf8').on('data', (chunk) => { error += chunk; });
  child.stdin.end(input);
  const [code, signal] = await once(child, 'close');
  return { code, signal, output, error };
}

test('gives sform the arguments and the input, and its exit code back', async () => {
  const script = 'process.stdin.on("data", (data) => console.log(JSON.stringify([...process.argv.slice(1), String(data)]))); process.exitCode = 44;';

  const result = await launch(['-e', script, '--', 'run', 'exe.a.b.c', '--', 'a b', '', '"q" & %PATH%'], { input: 'typed' });

  assert.equal(result.code, 44, result.error);
  assert.deepEqual(JSON.parse(result.output), ['run', 'exe.a.b.c', '--', 'a b', '', '"q" & %PATH%', 'typed']);
});

test('passes a signal on, and waits for sform', { skip: process.platform === 'win32' && 'Windows has no signals' }, async () => {
  for (const signal of ['SIGTERM', 'SIGINT', 'SIGHUP']) {
    const script = `process.on("${signal}", () => setTimeout(() => process.exit(7), 200)); setTimeout(() => {}, 20000); console.log("ready");`;

    const result = await launch(['-e', script], { onReady: (child) => child.kill(signal) });

    assert.deepEqual([result.code, result.signal], [7, null], signal);
  }
});

test('ends by the signal that ended sform', { skip: process.platform === 'win32' && 'Windows has no signals' }, async () => {
  const result = await launch(['-e', 'process.kill(process.pid, "SIGKILL")']);

  assert.equal(result.signal, 'SIGKILL');
});

// A pipe that Node has opened is non-blocking for every process that has it, and a program that does not expect that loses
// what a slow reader has not taken yet, or takes a slow writer for the end of its input.
test('leaves the streams as they are', { skip: process.platform === 'win32' && 'Windows has no non-blocking pipes' }, () => {
  const size = 1_000_000;
  rmSync(program);
  writeFileSync(program, '#!/bin/sh\nsleep 0.2\nexec cat\n', { mode: 0o755 });

  const result = spawnSync(
    'bash',
    ['-c', `(sleep 0.7; head -c ${size} /dev/zero) | "$0" "$1" | (sleep 1; wc -c); echo "\${PIPESTATUS[1]}"`, process.execPath, launcher],
    { cwd: work, encoding: 'utf8' },
  );

  assert.deepEqual(result.stdout.trim().split(/\s+/), [String(size), '0'], result.stderr);
});

test('says what is missing without the program of this system', async () => {
  rmSync(join(program, '..'), { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });

  const missing = await launch(['--version']);
  assert.equal(missing.code, 1);
  assert.equal(missing.output, '');
  assert.match(missing.error, new RegExp(`The package ${packageOf(target)} is missing`));

  writeFileSync(join(scope, 'sform', 'package.json'), JSON.stringify({ ...launcherManifest('1.2.3'), optionalDependencies: {} }));
  const unknown = await launch(['--version']);
  assert.equal(unknown.code, 1);
  assert.match(unknown.error, new RegExp(`sform has no build for ${process.platform} ${process.arch}`));
});
