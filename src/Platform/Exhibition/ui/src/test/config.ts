import type { AppConfig } from '@/boot/app-config'

/** The configuration of every unit test: each backend on its own origin, as in a deployment. */
export const testConfig: AppConfig = {
  apiBaseUrl: 'http://api.test/api',
  adminUrl: 'http://admin.test',
  directorUrl: 'http://director.test',
  apps: {
    cad: 'http://cad.test',
    crm: 'http://crm.test',
    hr: 'http://hr.test',
    social: 'http://social.test',
  },
  environmentName: 'test',
}
