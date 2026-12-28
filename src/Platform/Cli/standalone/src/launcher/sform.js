#!/usr/bin/env node
'use strict';

// Starts the sform that npm installed for this system, one of the optional dependencies of this package, and ends as it
// ends. It has the streams and the terminal of this process.
const { spawn } = require('node:child_process');
const { constants } = require('node:os');
const { isatty } = require('node:tty');
const { optionalDependencies } = require('./package.json');

const name = `@42for.net/sform-${process.platform}-${process.arch}`;
const child = spawn(findExecutable(), process.argv.slice(2), { stdio: 'inherit' });

// Ctrl+C and Ctrl+\ reach every process of a terminal, sform too, so this one only outlives them. A signal from
// elsewhere, and SIGTERM and SIGHUP, which a supervisor sends to this process alone, go on to sform.
// Asked by number: process.stdin and the others open the streams, which makes the pipes that sform shares non-blocking.
const isInTerminal = isatty(0) || isatty(1) || isatty(2);
const signals = process.platform === 'win32' ? ['SIGINT', 'SIGBREAK'] : ['SIGINT', 'SIGQUIT', 'SIGTERM', 'SIGHUP'];

for (const signal of signals) {
  const isForwarded = process.platform !== 'win32' && (!isInTerminal || signal === 'SIGTERM' || signal === 'SIGHUP');
  process.on(signal, () => isForwarded && child.kill(signal));
}

child.on('error', (error) => {
  console.error(`sform could not be started: ${error.message}`);
  process.exit(1);
});

child.on('exit', (code, signal) => {
  if (signal === null) {
    process.exit(code);
  }

  // Ended by a signal: this process ends by the same one, so that its parent sees it. Where that one does not end it,
  // by the code a shell gives it.
  process.exitCode = 128 + (constants.signals[signal] ?? 0);
  signals.forEach((handled) => process.removeAllListeners(handled));
  process.kill(process.pid, signal);
});

function findExecutable() {
  try {
    return require.resolve(`${name}/${process.platform === 'win32' ? 'sform.exe' : 'sform'}`);
  } catch {
    console.error(explain());
    process.exit(1);
  }
}

function explain() {
  if (!(name in optionalDependencies)) {
    return `sform has no build for ${process.platform} ${process.arch}. See https://42for.net/cli/sform for the other ways to install it.`;
  }

  if (process.platform === 'linux' && !process.report?.getReport().header.glibcVersionRuntime) {
    return 'sform needs a Linux with glibc, such as Debian or Ubuntu; it has no build for Alpine and other musl systems.';
  }

  return `The package ${name} is missing. Install @42for.net/sform with its optional dependencies (without --omit=optional or --no-optional), on this system: a node_modules of another one has the program of that one.`;
}
