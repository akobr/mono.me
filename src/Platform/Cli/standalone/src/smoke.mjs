// Runs a built sform, or the launcher of the npm package, against a stand-in API: that it starts on this system, signs a
// machine in, starts a command with its configuration, and gives back what the command gave.
//   node src/smoke.mjs --version <version> [--command <sform, sform.exe or sform.js>]
// Without --command, the build of this machine in .artifacts/sform-standalone.
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { once } from 'node:events';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { basename, dirname, join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { parseArgs } from 'node:util';
import { currentTarget, executableOf } from './targets.mjs';
import { isVersion, outputRoot } from './tools.mjs';

const { values } = parseArgs({ options: { command: { type: 'string' }, version: { type: 'string' } } });
assert.ok(isVersion(values.version), '--version <version> is the one of the build.');

const command = resolve(values.command ?? join(outputRoot, currentTarget().rid, executableOf(currentTarget())));
const isLauncher = command.endsWith('.js');
const isWindows = process.platform === 'win32';
const secret = 's3cr3t "välue" & %PATH% $HOME';
const work = mkdtempSync(join(tmpdir(), 'sform-smoke-'));
const home = join(work, 'home');
const project = '/api/v1/org1/proj1/default/configuration';

const api = createServer((request, response) => {
  const reply = (content, headers = {}) => {
    response.writeHead(200, { 'Content-Type': 'application/json', ...headers });
    response.end(JSON.stringify({ AnnotationKey: 'exe.shop.web.prod', Version: 1, Hash: 'h1', Content: content }));
  };

  switch (request.url) {
    case `${project}/exe.shop.web.prod/resolved`:
      return reply({ db: { host: 'db.local', password: secret }, port: 3000 });
    case `${project}/exe.shop.web.prod`:
      return reply({ db: { host: 'db.local', password: '@db.password' }, port: 3000 });
    case `${project}/exe.shop.web.withheld/resolved`:
      return reply({ db: { password: '@db.password' } }, { 'X-2S-Secrets-Withheld': 'mtls-required' });
    case `${project}/exe.shop.web.withheld`:
      return reply({ db: { password: '@db.password' } });
    default:
      response.writeHead(404);
      response.end();
  }
});

api.listen(0, '127.0.0.1');
await once(api, 'listening');

// What an app would do, as a file: its arguments, two of its variables, its input, a signal, an exit code.
const app = join(work, 'app.mjs');
writeFileSync(app, `
import { writeFileSync } from 'node:fs';
const [mode, ready] = process.argv.slice(2);
if (mode === 'wait') {
  process.on('SIGTERM', () => { console.log('stopped'); process.exit(7); });
  setTimeout(() => process.exit(1), 30_000);
  writeFileSync(ready, '');
} else {
  let input = '';
  for await (const chunk of process.stdin) input += chunk;
  console.log(JSON.stringify({ arguments: process.argv.slice(2), host: process.env.DB__HOST, password: process.env.DB__PASSWORD, port: process.env.PORT, input }));
  process.exitCode = 23;
}
`);

function environment(variables) {
  const inherited = Object.entries(process.env).filter(([name]) => !/^(STORYTELLER_|SFORM_|DB__|PORT$)/i.test(name));

  return {
    ...Object.fromEntries(inherited),
    DO_NOT_TRACK: '1',
    SFORM_HOME: home,
    STORYTELLER_ENDPOINT: `http://127.0.0.1:${api.address().port}/api`,
    STORYTELLER_API_KEY: `2s.${Buffer.from('org1:proj1:m1').toString('base64url')}.not-a-real-secret`,
    ...variables,
  };
}

async function sform(args, { variables = {}, input = '', onStarted } = {}) {
  const child = isLauncher
    ? spawn(process.execPath, [command, ...args], { env: environment(variables), cwd: work })
    : spawn(command, args, { env: environment(variables), cwd: work });
  const result = { output: '', error: '' };
  child.stdout.setEncoding('utf8').on('data', (chunk) => { result.output += chunk; });
  child.stderr.setEncoding('utf8').on('data', (chunk) => { result.error += chunk; });
  child.stdin.end(input);
  const timeout = setTimeout(() => child.kill('SIGKILL'), 60_000);
  const closed = once(child, 'close');
  await onStarted?.(child);
  [result.code, result.signal] = await closed;
  clearTimeout(timeout);
  return result;
}

function filesOf(folder) {
  return existsSync(folder) ? readdirSync(folder, { recursive: true, withFileTypes: true }).filter((entry) => entry.isFile()).map((entry) => join(entry.parentPath, entry.name)) : [];
}

const checks = {
  async 'prints its version'() {
    const result = await sform(['--version']);
    assert.equal(result.code, 0, JSON.stringify(result));
    assert.ok(result.output.includes(values.version.match(/^\d+\.\d+\.\d+/)[0]), result.output);
  },

  async 'starts a command with the configuration, and gives its output and exit code'() {
    const args = ['a b', '--prefix', '', '"q"', '%PATH%', 'x&y'];
    const result = await sform(['run', 'exe.shop.web.prod', '--', process.execPath, app, ...args], { input: 'typed' });
    assert.equal(result.code, 23, JSON.stringify(result));
    assert.deepEqual(JSON.parse(result.output), { arguments: args, host: 'db.local', password: secret, port: '3000', input: 'typed' });
    assert.equal(result.error, '');
  },

  async 'finds npm on the PATH'() {
    const result = await sform(['run', 'exe.shop.web.prod', '--', 'npm', '--version']);
    assert.equal(result.code, 0, JSON.stringify(result));
    assert.match(result.output, /^\d+\.\d+\.\d+\s*$/);
  },

  // npx and the scripts of node_modules/.bin are batch files there, which cmd.exe starts by rules of its own.
  async 'gives a batch file its arguments as they are'() {
    if (!isWindows) {
      return 'skipped, batch files are those of Windows';
    }

    const batch = join(work, 'a & b.cmd');
    writeFileSync(batch, `@"${process.execPath}" "${app}" %*\r\n`);
    const args = ['a b', '', 'x&echo injected', '%PATH%', '100%', '^', 'a|b>c<d', 'say "hi" & go', 'C:\\dir\\'];
    const result = await sform(['run', 'exe.shop.web.prod', '--', batch, ...args]);
    assert.equal(result.code, 23, JSON.stringify(result));
    assert.deepEqual(JSON.parse(result.output).arguments, args);
  },

  async 'starts nothing without the secrets'() {
    const result = await sform(['run', 'exe.shop.web.withheld', '--', process.execPath, app]);
    assert.equal(result.code, 2, JSON.stringify(result));
    assert.equal(result.output, '');
    assert.match(result.error, /mtls-required[^]*Nothing was started\./);
  },

  async 'passes a signal on, and waits for the end of the command'() {
    if (isWindows) {
      return 'skipped, Windows has no signals';
    }

    const ready = join(work, 'ready');
    const result = await sform(['run', 'exe.shop.web.prod', '--', process.execPath, app, 'wait', ready], {
      onStarted: async (child) => {
        while (!existsSync(ready) && child.exitCode === null && child.signalCode === null) {
          await delay(50);
        }

        child.kill('SIGTERM');
      },
    });

    assert.equal(result.output, 'stopped\n');
    assert.equal(result.code, 7, JSON.stringify(result));
  },

  // As an image of node:24-slim. Without DO_NOT_TRACK, whose requests over https would be the first of them; without
  // OpenSSL none goes out.
  async 'works without OpenSSL, and asks for it where it needs it'() {
    if (process.platform !== 'linux' || (spawnSync('ldconfig', ['-p'], { encoding: 'utf8' }).stdout ?? 'libssl.so.').includes('libssl.so.')) {
      return 'skipped, this system has OpenSSL, or needs none';
    }

    const tracked = { DO_NOT_TRACK: '', SFORM_TELEMETRY_OPTOUT: '' };
    const version = await sform(['--version'], { variables: tracked });
    assert.equal(version.code, 0, JSON.stringify(version));
    assert.equal(version.error, '');

    const local = await sform(['run', 'exe.shop.web.prod', '--', process.execPath, app], { variables: tracked });
    assert.equal(local.code, 23, JSON.stringify(local));

    const environmentFile = join(work, 'github-env');
    writeFileSync(environmentFile, '');
    const exported = await sform(['story', 'config', 'export', 'exe.shop.web.prod', '--github-env', '--prefix', 'APP_', '-e', 'app.env'], { variables: { ...tracked, GITHUB_ENV: environmentFile } });
    assert.equal(exported.code, 0, JSON.stringify(exported));
    assert.match(readFileSync(environmentFile, 'utf8'), /^APP_DB__HOST<<ghadelimiter_/m);

    const encrypted = await sform(['story', 'kv', 'reencrypt', 'db.password', '--private-key', 'key.pem', '--kid', 'team'], { variables: tracked });
    assert.equal(encrypted.code, 2, JSON.stringify(encrypted));
    assert.match(encrypted.output + encrypted.error, /needs OpenSSL/);

    const machine = await sform(['run', 'exe.shop.web.prod', '--', process.execPath, app], { variables: { ...tracked, STORYTELLER_ENDPOINT: 'https://localhost:1/api' } });
    assert.equal(machine.code, 2, JSON.stringify(machine));
    assert.equal(machine.output, '');
    assert.match(machine.error, /needs OpenSSL[^]*Nothing was started\./);

    const user = await sform(['account'], { variables: { ...tracked, STORYTELLER_ENDPOINT: '', STORYTELLER_API_KEY: '', SFORM_general__baseUrl: 'https://localhost:1/api' } });
    assert.equal(user.code, 2, JSON.stringify(user));
    assert.match(user.output + user.error, /needs OpenSSL/);
  },

  async 'keeps no value, and nothing next to the program'() {
    const written = filesOf(home).filter((file) => readFileSync(file, 'utf8').includes('s3cr3t'));
    assert.deepEqual(written, []);

    // The user's folder of Windows does not follow a variable, and a check leaves the one of the machine alone.
    if (isLauncher || isWindows) {
      return;
    }

    const before = filesOf(dirname(command));
    const user = join(work, 'user');
    mkdirSync(user);
    const result = await sform(['run', 'exe.shop.web.prod', '--', process.execPath, app], { variables: { SFORM_HOME: '', HOME: user } });
    assert.equal(result.code, 23, JSON.stringify(result));
    assert.deepEqual(filesOf(dirname(command)), before);
    assert.ok(filesOf(user).length > 0 && filesOf(user).every((file) => file.includes('.42for.net')), filesOf(user).join());
  },
};

let failed = 0;

for (const [name, check] of Object.entries(checks)) {
  try {
    console.log(`ok      ${name}${await check().then((note) => (note ? ` (${note})` : ''))}`);
  } catch (error) {
    failed++;
    console.error(`FAILED  ${name}\n${error.message}`);
  }
}

api.close();
rmSync(work, { recursive: true, force: true });
console.log(`${basename(command)} ${values.version} on ${process.platform} ${process.arch}: ${failed === 0 ? 'works' : `${failed} failed`}`);
process.exitCode = failed === 0 ? 0 : 1;
