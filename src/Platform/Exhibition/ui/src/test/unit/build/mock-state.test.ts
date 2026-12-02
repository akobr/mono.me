// @vitest-environment node
import { execFile } from 'node:child_process'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { promisify } from 'node:util'
import { describe, expect, it } from 'vitest'
import { defaultMockState, mockStates, parseDevMockArguments } from '../../../build/mock-state.ts'
import { defaultMockState as defaultOfTheApp, mockStates as statesOfTheApp } from '@/mock/state'

// `npm run dev:mock` runs build/dev-mock.ts with Node's type stripping, which neither Vitest nor vue-tsc uses; the
// error cases run it as npm does, without starting Vite.
const root = fileURLToPath(new URL('../../..', import.meta.url))
const script = path.join(root, 'build/dev-mock.ts')
const run = promisify(execFile)

describe('the options of npm run dev:mock', () => {
  it('knows the states of the mock', () => {
    expect(mockStates).toEqual(statesOfTheApp)
    expect(defaultMockState).toBe(defaultOfTheApp)
    expect(mockStates).toEqual(['signed-out', 'signed-in', 'member', 'closed'])
  })

  it('starts signed out without an option and keeps the arguments for Vite', () => {
    expect(parseDevMockArguments([])).toEqual({ state: 'signed-out', viteArguments: [] })
    expect(parseDevMockArguments(['--open', '--host', '0.0.0.0'])).toEqual({
      state: 'signed-out',
      viteArguments: ['--open', '--host', '0.0.0.0'],
    })
  })

  it('picks any state with --state', () => {
    expect(parseDevMockArguments(['--state=member'])).toEqual({ state: 'member', viteArguments: [] })
    expect(parseDevMockArguments(['--state', 'closed', '--open'])).toEqual({
      state: 'closed',
      viteArguments: ['--open'],
    })
    for (const state of mockStates) {
      expect(parseDevMockArguments([`--state=${state}`])).toEqual({ state, viteArguments: [] })
    }
  })

  it('refuses two states, an unknown one and --state without a name', () => {
    expect(parseDevMockArguments(['--state=member', '--state=closed'])).toEqual({
      error: 'Pick one state; got member and closed.',
    })
    expect(parseDevMockArguments(['--state=nope'])).toEqual({
      error: "Unknown state 'nope'; use one of signed-out, signed-in, member, closed.",
    })
    expect(parseDevMockArguments(['--state'])).toHaveProperty('error')
    expect(parseDevMockArguments(['--state', '--open'])).toHaveProperty('error')
  })

  it('runs with Node and stops with the usage for an unknown state, without starting Vite', async () => {
    const failure = run(process.execPath, [script, '--state=nope'], { cwd: root })

    await expect(failure).rejects.toMatchObject({
      code: 2,
      stderr: expect.stringContaining("Unknown state 'nope'"),
    })
    await expect(failure).rejects.toMatchObject({ stderr: expect.stringContaining('Usage: npm run dev:mock') })
  })
})
