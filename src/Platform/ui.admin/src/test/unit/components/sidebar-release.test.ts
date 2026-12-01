import { afterEach, describe, expect, it } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'
import type { AppConfig } from '@/boot/app-config'
import type { AuthService } from '@/boot/auth'
import { setBootState } from '@/boot/state'
import SidebarRelease from '@/components/shell/SidebarRelease.vue'
import UserMenu from '@/components/shell/UserMenu.vue'
import { useReleaseNotes } from '@/composables/useReleaseNotes'
import { mountInApp, settle } from '../../helpers'

// The lower left corner of the sidebar (424-367): the name of the environment, or in production the version of the
// app, which opens "What's new".
const version = __APP_VERSION__
const releaseNotes = useReleaseNotes()

function configure(environmentName?: string) {
  const config: AppConfig | undefined = environmentName ? { apiBaseUrl: 'http://api.test/api', environmentName } : undefined
  // The user menu reads the user of the session.
  setBootState({ status: 'ready', auth: { getUser: () => null } as unknown as AuthService, config })
}

afterEach(() => {
  setBootState({ status: 'error', message: 'The application has not started yet.' })
  releaseNotes.hide()
  document.body.innerHTML = ''
})

async function mountRelease(collapsed: boolean) {
  const view = mountInApp(SidebarRelease, { collapsed })
  await settle()
  const root = () => view.host.find('[data-sidebar-release]')
  return { ...view, root }
}

describe('the sidebar footer outside production', () => {
  it('shows the name of the environment as before', async () => {
    configure('mock')
    const { host, root } = await mountRelease(false)

    expect(root().text()).toBe('mock')
    expect(root().find('button').exists()).toBe(false)
    expect(root().get('span[data-slot="base"]').text()).toBe('mock')
    host.unmount()
  })

  it('shows nothing in the icon rail, so the rail keeps only the collapse button', async () => {
    configure('local')
    const { host, root } = await mountRelease(true)

    expect(root().exists()).toBe(false)
    host.unmount()
  })

  it('shows nothing before the configuration is known', async () => {
    configure()
    const { host, root } = await mountRelease(false)

    expect(root().exists()).toBe(false)
    host.unmount()
  })
})

describe('the sidebar footer in production', () => {
  it.each(['production', ' Production '])('shows the version instead of %j, and it opens what is new', async (name) => {
    configure(name)
    const { host, root } = await mountRelease(false)

    const button = root().get('button')
    expect(root().text()).toBe(`v${version}`)
    expect(root().text()).not.toContain('production')
    expect(button.attributes('aria-label')).toBe(`v${version}, what's new`)
    expect(releaseNotes.open.value).toBe(false)

    await button.trigger('click')
    expect(releaseNotes.open.value).toBe(true)
    host.unmount()
  })

  it('shows the version as an icon button in the icon rail', async () => {
    configure('production')
    const { host, root } = await mountRelease(true)

    const button = root().get('button')
    expect(button.text()).toBe('')
    expect(button.attributes('aria-label')).toBe(`Version ${version}, what's new`)
    expect(root().classes()).toContain('flex-col')

    await button.trigger('click')
    expect(releaseNotes.open.value).toBe(true)
    host.unmount()
  })
})

describe('the user menu', () => {
  it("opens what is new with What's new", async () => {
    configure('mock')
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [{ path: '/:pathMatch(.*)*', component: { render: () => null } }],
    })
    const view = mountInApp(UserMenu, {}, [router])
    await settle()

    await view.host.get('button').trigger('click')
    await settle()
    const item = [...document.body.querySelectorAll<HTMLElement>('[role="menuitem"]')].find(
      (element) => element.textContent?.trim() === "What's new",
    )
    expect(item).toBeDefined()

    item!.click()
    await settle()
    expect(releaseNotes.open.value).toBe(true)
    view.host.unmount()
  })
})
