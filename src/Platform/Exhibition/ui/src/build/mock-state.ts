// The states of the mock and the option `npm run dev:mock` takes to start in one (build/dev-mock.ts). The list mirrors
// `mockStates` of app/mock/state.ts, which Node cannot import (no `@/` alias); a unit test keeps them equal.

export const mockStates = ['signed-out', 'signed-in', 'member', 'closed'] as const

export type MockState = (typeof mockStates)[number]

/** The state without an option: a visitor who has not signed in. */
export const defaultMockState: MockState = 'signed-out'

export type DevMockArguments = { state: MockState; viteArguments: string[] } | { error: string }

export const devMockUsage = [
  'Usage: npm run dev:mock [-- --state=<name>] [vite options]',
  '  (none)               signed out: the user-only calls of the 2S API answer 401',
  '  --state=signed-in    signed in, no account yet, the exhibition offered',
  '  --state=member       signed in, a Reader of the exhibition',
  '  --state=closed       signed in, the exhibition closed (404)',
].join('\n')

const isState = (value: string): value is MockState => (mockStates as readonly string[]).includes(value)

/**
 * Takes the state option out of the arguments of `npm run dev:mock -- …`; every other argument is kept, in order, for
 * Vite. At most one state is allowed.
 */
export function parseDevMockArguments(args: readonly string[]): DevMockArguments {
  const chosen: string[] = []
  const viteArguments: string[] = []

  for (let index = 0; index < args.length; index++) {
    const arg = args[index]!
    if (arg.startsWith('--state=')) {
      chosen.push(arg.slice('--state='.length))
    } else if (arg === '--state') {
      const name = args[index + 1]
      if (name === undefined || name.startsWith('-')) {
        return { error: `--state needs a name: ${mockStates.join(', ')}.` }
      }
      chosen.push(name)
      index++
    } else {
      viteArguments.push(arg)
    }
  }

  if (chosen.length > 1) {
    return { error: `Pick one state; got ${chosen.join(' and ')}.` }
  }

  const state = chosen[0] ?? defaultMockState
  if (!isState(state)) {
    return { error: `Unknown state '${state}'; use one of ${mockStates.join(', ')}.` }
  }
  return { state, viteArguments }
}
