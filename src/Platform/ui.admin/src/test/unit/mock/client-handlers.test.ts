import { afterAll, beforeAll, describe, expect, it } from 'vitest'
import { setupServer } from 'msw/node'
import { clientConfigurationRoute, withClientConfiguration } from '@/boot/client-configuration'
import { mockHandlers } from '@/mock/all-handlers'
import { loadDb, saveDb } from '@/mock/db'

// The settings of the app that the mock API answers (424-607), as the app reads them in its boot.

const server = setupServer(...mockHandlers)
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterAll(() => server.close())

const config = { apiBaseUrl: 'http://api.test/api', environmentName: 'mock' }

describe('the configuration of the clients', () => {
  it('says nothing in the datasets', async () => {
    const response = await fetch(`${config.apiBaseUrl}/${clientConfigurationRoute}`)
    expect(await response.json()).toEqual({})
  })

  it.each([true, false])('says whether to show what the deployment does not offer: %s', async (show) => {
    const db = loadDb()
    db.showNotOffered = show
    saveDb(db)

    expect((await withClientConfiguration(config, {} as ImportMetaEnv)).showNotOffered).toBe(show)
  })
})
