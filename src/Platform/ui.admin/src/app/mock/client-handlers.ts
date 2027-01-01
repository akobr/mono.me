import { http, HttpResponse, type HttpHandler } from 'msw'
import { clientConfigurationRoute } from '@/boot/client-configuration'
import { loadDb } from './db'

// The settings of the admin UI that the API takes from its own configuration (section Clients:AdminUi). The telemetry
// settings are not here: nothing is sent in the mock mode.
export const clientHandlers: HttpHandler[] = [
  http.get(`*/${clientConfigurationRoute}`, () => {
    const { showNotOffered } = loadDb()
    return HttpResponse.json(showNotOffered === undefined ? {} : { AdminUi: { ShowNotOffered: showNotOffered } })
  }),
]
