import type { HttpHandler } from 'msw'
import { accessManagementHandlers } from './access-handlers'
import { agreementHandlers } from './agreement-handlers'
import { aiAppHandlers } from './ai-app-handlers'
import { annotationHandlers } from './annotation-handlers'
import { clientHandlers } from './client-handlers'
import { configurationHandlers } from './configuration-handlers'
import { deletionGate, deletionHandlers } from './deletion-handlers'
import { keyValueHandlers } from './key-value-handlers'
import { accessHandlers, bindingHandlers, viewHandlers } from './handlers'
import { organizationHandlers } from './organization-handlers'
import { projectSettingsHandlers } from './project-settings-handlers'
import { transferHandlers } from './transfer-handlers'
import { templateSchemaHandlers } from './template-schema-handlers'

/** Every hand-written mock handler, in matching order (before the generated Faker handlers). */
export const mockHandlers: HttpHandler[] = [
  // The gate of deleted targets first (424-390): it answers 404 …Deleted, or lets the request through.
  ...deletionGate,
  ...deletionHandlers,
  ...clientHandlers,
  ...accessHandlers,
  ...organizationHandlers,
  ...agreementHandlers,
  ...aiAppHandlers,
  ...accessManagementHandlers,
  ...projectSettingsHandlers,
  ...viewHandlers,
  ...bindingHandlers,
  ...annotationHandlers,
  ...transferHandlers,
  // The definition route (configuration-schema/{key}/definition) must win over configuration-schema/{key}/…
  ...configurationHandlers,
  ...templateSchemaHandlers,
  ...keyValueHandlers,
]
