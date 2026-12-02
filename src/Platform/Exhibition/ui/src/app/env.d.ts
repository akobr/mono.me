/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_API_BASE_URL?: string
  readonly VITE_AUTH_API_HOSTNAME?: string
  readonly VITE_AUTH_LOCAL_STORAGE_SESSION?: string
  readonly VITE_ADMIN_URL?: string
  readonly VITE_DIRECTOR_URL?: string
  readonly VITE_APP_CAD_URL?: string
  readonly VITE_APP_CRM_URL?: string
  readonly VITE_APP_HR_URL?: string
  readonly VITE_APP_SOCIAL_URL?: string
  readonly VITE_ENVIRONMENT_NAME?: string
  /** The state `npm run dev:mock` starts the mock in (build/dev-mock.ts); app/mock/state.ts reads it at start-up. */
  readonly VITE_MOCK_STATE?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
