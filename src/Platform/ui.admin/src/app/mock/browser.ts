import { setupWorker } from 'msw/browser'
import type {
  KeyValueProtection,
  MachineAccess,
  MachineCredentialKind,
  ProjectSettingsMergePatch,
} from '@42for.net/2splatform.sdk'
import { getStorytellerMock } from '@42for.net/2splatform.sdk/msw'
import { clientConfigurationCacheKey } from '@/boot/client-configuration'
import { clearCatalogSnapshots } from '@/stores/catalog'
import { mockAgreements } from './agreements'
import { accountActor } from './audit'
import {
  applyStartScenario,
  launchScenario,
  loadDb,
  resetDb,
  saveDb,
  type MockExhibition,
  type MockScenario,
} from './db'
import { getDocument, latest, putVersion, type ScopeRef } from './documents'
import { mockHandlers } from './all-handlers'
import type { MockPlan } from './features'
import { setStaleSignIn } from './step-up'
import {
  invalidSettingsMessage,
  patchProjectSettings,
  projectSettingsOf,
  storeProjectSettings,
} from './project-settings'

declare global {
  interface Window {
    storytellerMock?: {
      reset: (scenario?: MockScenario) => void
      /** Saves a new configuration version as another user, like a concurrent edit (E2E conflict flow). */
      changeConfiguration: (key: string, changes: Record<string, unknown>, scope?: ScopeRef) => void
      /** Adds a machine to a project as its Owner would, for what a lower role may do with it (E2E access flows). */
      addMachine: (projectKey: string, machine: MachineAccess) => void
      /**
       * Turns credential kinds off for the whole deployment, as MachineAuth:DisabledCredentialKinds does (424-480); an
       * empty list offers every kind again. A test opens the page again.
       */
      turnOffCredentialKinds: (kinds: MachineCredentialKind[]) => void
      /** Turns secret levels off for the whole deployment, as KeyValues:DisabledProtections does (424-458). */
      turnOffProtections: (levels: KeyValueProtection[]) => void
      /**
       * Shows or hides what the deployment doesn't offer, as Clients:AdminUi:ShowNotOffered does (424-607); without a
       * value the deployment says nothing, which shows it. The app asks while it starts, so a test opens the page again.
       */
      showNotOffered: (show?: boolean) => void
      /** Gives an organization a plan as the operator does, or none with null: nothing limits it then (424-458). */
      setPlan: (organization: string, plan: MockPlan | null) => void
      /** Sets the exhibition, or none with null; onboarding asks for it once per page load (E2E onboarding flows). */
      setExhibition: (value: MockExhibition | null) => void
      /**
       * Makes the sign-in of the tab stale (false: recent again): the guarded operations answer the step-up 401 until
       * the mock sign-in with maxAge (424-264).
       */
      staleSignIn: (stale?: boolean) => void
      /** Merges a patch into a project's settings as another user, like a concurrent change (E2E 412 flow, 424-266). */
      changeProjectSettings: (projectKey: string, patch: ProjectSettingsMergePatch) => void
      /**
       * Publishes new versions of the agreements, with the same links (424-279). The admin UI loads them once per
       * session, so a test opens the page again: the account is asked to accept them.
       */
      setAgreements: (customerLicense: string, dataProcessing: string) => void
      /**
       * Empties the account's record of the agreements, as of an account created before them: it is asked once, as a
       * business (424-357).
       */
      forgetAgreements: () => void
    }
  }
}

const defaultScope: ScopeRef = { org: 'acme', project: 'billing', view: 'default' }

/**
 * A dataset starts: no catalog snapshot of another dataset shows for a scope of the same name. The settings of the
 * projects (the showcase's type names, colors and icons) are part of its seed, on the access points (424-266).
 */
async function startDataset(scenario?: MockScenario): Promise<void> {
  resetDb(scenario)
  forgetClientConfiguration()
  await clearCatalogSnapshots()
}

/** Drops the settings of the app that the tab has read, which it keeps for some minutes. */
function forgetClientConfiguration(): void {
  for (const key of Object.keys(sessionStorage)) {
    if (key.startsWith(clientConfigurationCacheKey)) {
      sessionStorage.removeItem(key)
    }
  }
}

/** Starts MSW in the browser: the coherent mock handlers first, the generated Faker handlers as the fallback. */
export async function startMockApi(): Promise<void> {
  // The seed is stored at once, so a reload keeps the dataset (and its timestamps) until it is reset.
  if (applyStartScenario(launchScenario(import.meta.env.VITE_MOCK_DATASET))) {
    await startDataset()
  }
  const worker = setupWorker(...mockHandlers, ...getStorytellerMock())

  await worker.start({ onUnhandledRequest: 'bypass', quiet: true, serviceWorker: { url: '/mockServiceWorker.js' } })

  window.storytellerMock = {
    reset: (scenario) => void startDataset(scenario),
    changeConfiguration: (key, changes, scope = defaultScope) => {
      const db = loadDb()
      const id = `configuration:${key}` as const
      const content = { ...latest(getDocument(db, scope, id))?.Content, ...changes }
      putVersion(db, scope, id, content).Modified.By = accountActor('user_01MOCKGRACE')
      saveDb(db)
    },
    addMachine: (projectKey, machine) => {
      const db = loadDb()
      ;((db.machines ??= {})[projectKey] ??= []).push(machine)
      saveDb(db)
    },
    turnOffCredentialKinds: (kinds) => {
      const db = loadDb()
      db.turnedOffCredentialKinds = kinds
      saveDb(db)
    },
    turnOffProtections: (levels) => {
      const db = loadDb()
      db.turnedOffProtections = levels
      saveDb(db)
    },
    showNotOffered: (show) => {
      const db = loadDb()
      db.showNotOffered = show
      saveDb(db)
      forgetClientConfiguration()
    },
    setPlan: (organization, plan) => {
      const db = loadDb()
      const plans = (db.plans ??= {})
      if (plan) {
        plans[organization] = plan
      } else {
        delete plans[organization]
      }
      saveDb(db)
    },
    setExhibition: (value) => {
      const db = loadDb()
      db.exhibition = value
      saveDb(db)
    },
    staleSignIn: (stale = true) => setStaleSignIn(stale),
    changeProjectSettings: (projectKey, patch) => {
      const db = loadDb()
      const result = patchProjectSettings(projectSettingsOf(db, projectKey), patch as Record<string, unknown>)
      if (!result.valid) {
        throw new Error(invalidSettingsMessage(result.problems))
      }
      storeProjectSettings(db, projectKey, result.settings, accountActor('user_01MOCKGRACE'))
      saveDb(db)
    },
    setAgreements: (customerLicense, dataProcessing) => {
      const db = loadDb()
      const current = db.agreements ?? mockAgreements()
      db.agreements = {
        CustomerLicense: { ...current.CustomerLicense, Version: customerLicense },
        DataProcessing: { ...current.DataProcessing, Version: dataProcessing },
      }
      saveDb(db)
    },
    forgetAgreements: () => {
      const db = loadDb()
      if (db.account) {
        db.account.Agreements = []
        delete db.account.SignedUpAs
      }
      saveDb(db)
    },
  }
}
