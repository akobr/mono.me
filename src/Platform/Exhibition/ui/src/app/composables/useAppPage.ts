import { computed, ref, type ComputedRef, type Ref } from 'vue'
import { useRoute, useRouter, type RouteLocationRaw } from 'vue-router'
import type { z } from 'zod'
import { appClient } from '@/api/apps'
import {
  appErrorCodes,
  commonSettingsSchema,
  sessionStateSchema,
  type CommonSettings,
  type SessionState,
  type TenantView,
  type TypedTenant,
} from '@/api/app-schemas'
import { asBackendError, clientErrorCodes, BackendError } from '@/api/errors'
import { firstIssue } from '@/api/http'
import { useAnnouncerStore } from '@/stores/announcer'
import type { AppFeed } from '@/stores/app-feeds'
import { appCards, type AppInfo, type AppName } from '@/utils/apps'
import type { ValueMarks } from '@/utils/changes'
import { actTexts } from '@/utils/shell-texts'
import { useAppTenants } from './useAppTenants'

/** The schemas of one application's own parts. Without one, the part stays as open as the common contract. */
export interface AppPageSchemas<TSettings, TState, TChoices> {
  /** The tenant's `settings`: start from `commonSettingsShape`. */
  settings?: z.ZodType<TSettings>
  /** The visitor's `state` in a tenant: start from `sessionStateShape`. */
  state?: z.ZodType<TState>
  /** `choices` of GET /api/app, for an application that publishes some. */
  choices?: z.ZodType<TChoices>
}

/**
 * What an action came to, in one shape that a page can show. Only `done` has a result; every other kind has a
 * `message` for the visitor, which is the application's own sentence or a fixed text of the SPA.
 */
export type ActResult<TResult, TState> =
  | { kind: 'done'; result: TResult; state: TState }
  /** The configuration said no: a quota, a limit, a feature that is off. No error. */
  | { kind: 'refused'; message: string }
  /** The tenant is disabled, scheduled or expired: the application takes no work for it. */
  | { kind: 'inactive'; message: string; tenantStatus?: string }
  /** The input is not one the application takes. */
  | { kind: 'invalid'; message: string }
  /** Too many requests: try again after `retryAfterSeconds`. */
  | { kind: 'rateLimited'; message: string; retryAfterSeconds: number }
  /** Anything else: no answer, a failure of the platform, an answer of another shape. */
  | { kind: 'failed'; message: string; error: BackendError }

/** What `useAppPage` gives an application's page, and what `<AppShell :page>` draws its frame from. */
export interface AppPage<TSettings = CommonSettings, TState = SessionState, TChoices = Record<string, unknown>> {
  readonly app: AppName
  /** The application as the wizard introduces it: its title and icon. */
  readonly card: AppInfo
  /** The shared feed of the application: its phase, its tenants, the marks, GET /api/app. */
  readonly feed: AppFeed
  /** The key of the tenant that is shown: `?tenant=` of the address, or the first tenant. */
  readonly tenantKey: ComputedRef<string | undefined>
  /** The `?tenant=` of the address when no tenant has that key; the first tenant is shown instead. */
  readonly unknownTenant: ComputedRef<string | undefined>
  /** The address of the page with another tenant: what the switcher links to. */
  tenantLocation(key: string): RouteLocationRaw
  /** Shows another tenant, or drops `?tenant=` from the address when called without a key. */
  select(key?: string): Promise<void>
  /** The tenant that is shown, as every application answers it. The shell draws this one. */
  readonly view: ComputedRef<TenantView | undefined>
  /** The same tenant by the page's own schemas; undefined without a tenant, and while `mismatch` says why. */
  readonly tenant: ComputedRef<TypedTenant<TSettings, TState> | undefined>
  /** The typed settings of the tenant; undefined while the application has not read its configuration. */
  readonly settings: ComputedRef<TSettings | undefined>
  /** The visitor's typed state in the tenant. */
  readonly state: ComputedRef<TState | undefined>
  /** True for a tenant whose status is Active: only then the application takes an action. */
  readonly active: ComputedRef<boolean>
  /** Where the tenant did not fit the page's schemas; the shell then shows that in place of the application. */
  readonly mismatch: ComputedRef<string | undefined>
  /** The values of the tenant that changed in the last ten seconds, by path: for a page that flashes its own parts. */
  readonly marks: ComputedRef<ValueMarks>
  /** `choices` of GET /api/app by the page's schema; undefined until it came, or when it does not fit. */
  readonly choices: ComputedRef<TChoices | undefined>
  /** The action that is on its way, for the loading state of its button. */
  readonly acting: Readonly<Ref<string | undefined>>
  /**
   * POST /api/tenants/{key}/{action} for the tenant that is shown. It never throws: the answer and every failure
   * come back as one `ActResult`. The tenant's state is taken from the answer at once, without waiting for a poll.
   * `result` checks the result of a done action and gives it its type.
   */
  act<TResult = unknown>(
    action: string,
    body?: unknown,
    result?: z.ZodType<TResult>,
  ): Promise<ActResult<TResult, TState>>
  /**
   * Says what an action came to, once, in the polite live region of the layout, which is in the page before any
   * answer: a region that arrives together with its text is skipped by some screen readers. An action that was not
   * done is said as `<ActNotice>` shows it, its title and the message; a done one in the sentence that `done` makes
   * of its result, and not at all without one (the page then has a region of its own for it). Call it once the
   * focus is where it stays: a focus that moves right after cuts the sentence short.
   */
  announce<TResult>(outcome: ActResult<TResult, TState>, done?: (result: TResult) => string | undefined): void
}

/**
 * One application's page: the feed of its tenants, the tenant of `?tenant=`, typed by the page's schemas, and `act`.
 * The page gives the returned object to `<AppShell :page>` and puts its own part into the shell's slot.
 *
 *   const page = useAppPage('crm', { settings: crmSettingsSchema, state: crmStateSchema })
 *   const answer = await page.act('tickets', { category }, ticketResultSchema)
 */
export function useAppPage<TSettings = CommonSettings, TState = SessionState, TChoices = Record<string, unknown>>(
  app: AppName,
  schemas: AppPageSchemas<TSettings, TState, TChoices> = {},
): AppPage<TSettings, TState, TChoices> {
  const route = useRoute()
  const router = useRouter()
  const feed = useAppTenants(app)
  const client = appClient(app)
  const announcer = useAnnouncerStore()
  const card = appCards[app]

  const settingsSchema = (schemas.settings ?? commonSettingsSchema) as z.ZodType<TSettings>
  const stateSchema = (schemas.state ?? sessionStateSchema) as z.ZodType<TState>

  // The query of an address is untrusted and may come as an array.
  const asked = computed(() => {
    const value = Array.isArray(route.query.tenant) ? route.query.tenant[0] : route.query.tenant
    return typeof value === 'string' && value.length > 0 ? value : undefined
  })

  const known = computed(() => asked.value !== undefined && feed.tenant(asked.value) !== undefined)
  const tenantKey = computed(() => (known.value ? asked.value : feed.tenants.value[0]?.key))
  const unknownTenant = computed(() => (feed.ready.value && !known.value ? asked.value : undefined))
  const view = computed(() => feed.tenant(tenantKey.value))

  const typed = computed<{ tenant?: TypedTenant<TSettings, TState>; mismatch?: string }>(() => {
    const current = view.value
    if (!current) {
      return {}
    }

    const state = stateSchema.safeParse(current.state)
    if (!state.success) {
      return { mismatch: `state: ${firstIssue(state.error)}` }
    }
    if (current.settings === undefined) {
      return { tenant: { ...current, settings: undefined, state: state.data } }
    }

    const settings = settingsSchema.safeParse(current.settings)
    return settings.success
      ? { tenant: { ...current, settings: settings.data, state: state.data } }
      : { mismatch: `settings: ${firstIssue(settings.error)}` }
  })

  const choices = computed(() => {
    const published = feed.info.value?.choices
    if (published === undefined) {
      return undefined
    }
    if (!schemas.choices) {
      return published as TChoices
    }

    const parsed = schemas.choices.safeParse(published)
    return parsed.success ? parsed.data : undefined
  })

  const acting = ref<string>()

  function tenantLocation(key: string): RouteLocationRaw {
    return { path: route.path, query: { ...route.query, tenant: key } }
  }

  async function select(key?: string): Promise<void> {
    const { tenant: _dropped, ...others } = route.query
    await router.replace({ path: route.path, query: key === undefined ? others : { ...others, tenant: key } })
  }

  const failed = <TResult>(error: BackendError): ActResult<TResult, TState> => ({
    kind: 'failed',
    message: error.detail,
    error,
  })

  async function act<TResult = unknown>(
    action: string,
    body?: unknown,
    result?: z.ZodType<TResult>,
  ): Promise<ActResult<TResult, TState>> {
    const key = tenantKey.value
    if (key === undefined) {
      return failed(new BackendError(app, 0, clientErrorCodes.failed, `${card.title} shows no tenant to act in.`))
    }

    acting.value = action
    try {
      const answer = await client.postAction(key, action, body)
      // Both a done and a refused action answer the visitor's state after it.
      feed.setState(key, answer.state)

      if (answer.outcome === 'Refused') {
        return { kind: 'refused', message: answer.reason }
      }

      const state = stateSchema.safeParse(answer.state)
      const checked = result
        ? result.safeParse(answer.result)
        : { success: true as const, data: answer.result as TResult }
      if (!state.success || !checked.success) {
        const where = state.success ? `result: ${firstIssue(checked.error!)}` : `state: ${firstIssue(state.error)}`
        return failed(
          new BackendError(
            app,
            200,
            clientErrorCodes.invalidAnswer,
            `${card.title} answered something this page does not understand (${where}).`,
          ),
        )
      }

      return { kind: 'done', result: checked.data, state: state.data }
    } catch (error) {
      const failure = asBackendError(error, app)

      if (failure.code === appErrorCodes.tenantInactive) {
        // The status changed since the last poll: ask now, so the page shows it in place of the actions.
        void feed.refresh()
        return { kind: 'inactive', message: failure.detail, tenantStatus: failure.tenantStatus }
      }
      if (failure.status === 429) {
        return { kind: 'rateLimited', message: failure.detail, retryAfterSeconds: failure.retryAfterSeconds ?? 60 }
      }
      if (failure.status === 400) {
        return { kind: 'invalid', message: failure.detail }
      }
      if (failure.code === appErrorCodes.tenantNotFound) {
        void feed.refresh()
      }
      return failed(failure)
    } finally {
      acting.value = undefined
    }
  }

  function announce<TResult>(
    outcome: ActResult<TResult, TState>,
    done?: (result: TResult) => string | undefined,
  ): void {
    const sentence = outcome.kind === 'done' ? done?.(outcome.result) : `${actTexts[outcome.kind]}. ${outcome.message}`
    if (sentence) {
      announcer.announce(sentence)
    }
  }

  return {
    app,
    card,
    feed,
    tenantKey,
    unknownTenant,
    tenantLocation,
    select,
    view,
    tenant: computed(() => typed.value.tenant),
    settings: computed(() => typed.value.tenant?.settings),
    state: computed(() => typed.value.tenant?.state),
    active: computed(() => view.value?.status === 'Active'),
    mismatch: computed(() => typed.value.mismatch),
    marks: computed(() => feed.marksOf(tenantKey.value)),
    choices,
    acting,
    act,
    announce,
  }
}
