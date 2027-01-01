/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_API_BASE_URL?: string
  readonly VITE_AUTH_API_HOSTNAME?: string
  readonly VITE_AUTH_LOCAL_STORAGE_SESSION?: string
  readonly VITE_ENVIRONMENT_NAME?: string
  readonly VITE_SENTRY_DSN?: string
  readonly VITE_POSTHOG_PROJECT_TOKEN?: string
  readonly VITE_POSTHOG_HOST?: string
  /** `false` hides what the deployment doesn't offer, and `true` shows it, whatever the platform says (424-607). */
  readonly VITE_SHOW_NOT_OFFERED?: string
  /** The telemetry of local runs when neither VITE_* nor the platform sets it (.env.development only). */
  readonly VITE_DEFAULT_SENTRY_DSN?: string
  readonly VITE_DEFAULT_POSTHOG_PROJECT_TOKEN?: string
  readonly VITE_DEFAULT_POSTHOG_HOST?: string
  /** The mock dataset `npm run dev:mock` picked (build/dev-mock.ts); the e2e build reads it at start-up. */
  readonly VITE_MOCK_DATASET?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}

/** The version of package.json, put into the bundle by build/app-version.ts (424-367). */
// oxlint-disable-next-line no-underscore-dangle -- Vite's defines are named __LIKE_THIS__
declare const __APP_VERSION__: string
