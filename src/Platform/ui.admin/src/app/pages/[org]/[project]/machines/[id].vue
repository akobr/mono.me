<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import type { FederationRule, MachineAccess } from '@42for.net/2splatform.sdk'
import { useGetFederatedIssuers, useGetMachineAccess } from '@42for.net/2splatform.sdk/vue-query'
import { capabilityRoles } from '@/composables/useRole'
import { useContextStore } from '@/stores/context'
import { useSessionStore } from '@/stores/session'
import { roleRequiredError } from '@/utils/errors'
import { audienceDiffers } from '@/utils/federation'
import {
  credentialKindLabel,
  isFederated,
  isManagementScope,
  requiredRoleFor,
  scopeDescriptions,
  scopeLabel,
} from '@/utils/machines'

// One machine access: its runtime and management scopes (424-79), restriction, credential kind and certificate (with
// its lifetime and expiry). Reset and delete live in the list. A Federated machine (424-46) shows its token endpoint and
// federation rules instead of a certificate; Contributors edit the rules here (FederationRulesDialog) and can show the
// setup again, but only users with the role the scopes of the machine need (an Administrator for management scopes,
// ContributorWithSecrets for secrets scopes) edit its rules, as the API refuses them otherwise (424-79). A rule whose
// issuer was deleted, or whose audience is not the token endpoint (the UI presets it from the address it calls the API
// at, which a proxy or the API's public base URL can change), is flagged. Below Contributor, as on the list, the panel
// does not ask for the machine and shows No access with Retry, which reloads the account (424-164), only while the
// context has the project. A machine with a Secrets scope that the project gives no secrets to says why (424-480), and
// one whose kind the plan of the organization doesn't include any more says until when it works (424-458).
const route = useRoute()
const router = useRouter()
const context = useContextStore()
const session = useSessionStore()
const canManage = useCan('machines')
const noAccess = roleRequiredError(capabilityRoles.machines, 'Machines')

const id = computed(() => String((route.params as { id: string }).id))
const machine = useGetMachineAccess(
  () => context.org ?? '',
  () => context.project ?? '',
  id,
  { query: { enabled: () => !!context.project && canManage.value, meta: { silent: true } } },
)
const federated = computed(() => isFederated(machine.data.value?.CredentialKind))
const canGiveScopes = useCan(() => requiredRoleFor(machine.data.value))
const canEditRules = computed(() => canManage.value && canGiveScopes.value)
const runtime = computed(() => machine.data.value?.Scopes?.filter((scope) => !isManagementScope(scope)) ?? [])
const management = computed(() => machine.data.value?.Scopes?.filter(isManagementScope) ?? [])

// The trusted issuers tell which rules name an issuer that was deleted (those rules match no token), and the platform
// of the others: all but Azure's request their tokens for the token endpoint.
const issuers = useGetFederatedIssuers(
  () => context.org ?? '',
  () => context.project ?? '',
  { query: { enabled: () => federated.value && canManage.value, meta: { silent: true } } },
)
const missingIssuer = (name?: string) =>
  issuers.isSuccess.value && !issuers.data.value?.some((issuer) => issuer.Name === name)
const otherAudience = (rule: FederationRule) =>
  issuers.isSuccess.value && audienceDiffers(rule, issuers.data.value, machine.data.value?.TokenEndpoint)

const editingRules = ref(false)
const setup = ref<MachineAccess>()

function close() {
  void router.push(`/${context.org}/${context.project}/machines`)
}
</script>

<template>
  <DetailPanel id="machine-detail" :title="id" @close="close">
    <template #header="{ close: closePanel }">
      <div class="flex items-center gap-2 border-b border-default px-4 py-3">
        <UIcon name="i-lucide-computer" class="size-5 text-muted" />
        <h2 class="flex-1 truncate font-mono text-sm font-semibold">{{ id }}</h2>
        <DetailPanelActions />
        <UButton icon="i-lucide-x" color="neutral" variant="ghost" size="sm" aria-label="Close" @click="closePanel" />
      </div>
    </template>
    <div class="space-y-6 p-4">
      <ErrorState v-if="context.projectKey && !canManage" :error="noAccess" @retry="session.loadAccount(true)" />
      <LoadingState v-else-if="machine.isPending.value" />
      <ErrorState v-else-if="machine.isError.value" :error="machine.error.value" @retry="machine.refetch()" />
      <template v-else>
        <MachinePlanNotice v-if="machine.data.value" :machines="[machine.data.value]" single />
        <SecretDeliveryHint :scopes="machine.data.value?.Scopes" :kind="machine.data.value?.CredentialKind" link />
        <dl class="grid grid-cols-[10rem_minmax(0,1fr)] gap-x-4 gap-y-3 text-sm">
          <dt class="text-muted">Runtime scopes</dt>
          <dd v-if="runtime.length">
            <ul class="space-y-2">
              <li v-for="scope in runtime" :key="scope">
                <UBadge :label="scopeLabel(scope)" color="neutral" variant="outline" size="sm" />
                <p class="mt-1 text-xs text-muted">{{ scopeDescriptions[scope] }}</p>
              </li>
            </ul>
          </dd>
          <dd v-else>None</dd>
          <dt class="text-muted">Management scopes</dt>
          <dd v-if="management.length">
            <ul class="space-y-2">
              <li v-for="scope in management" :key="scope">
                <UBadge :label="scopeLabel(scope)" color="neutral" variant="subtle" size="sm" />
                <p class="mt-1 text-xs text-muted">{{ scopeDescriptions[scope] }}</p>
              </li>
            </ul>
          </dd>
          <dd v-else>None</dd>
          <dt class="text-muted">Annotation</dt>
          <dd class="font-mono text-xs">{{ machine.data.value?.AnnotationKey ?? 'any annotation' }}</dd>
          <dt class="text-muted">Credentials</dt>
          <dd>{{ credentialKindLabel(machine.data.value?.CredentialKind) }}</dd>
          <dt class="text-muted">Object id</dt>
          <dd class="font-mono text-xs break-all">{{ machine.data.value?.ObjectId ?? '–' }}</dd>
          <template v-if="!federated">
            <dt class="text-muted">Certificate</dt>
            <dd v-if="machine.data.value?.UsesSharedCertificate">A shared certificate of the project</dd>
            <dd v-else class="font-mono text-xs break-all">{{ machine.data.value?.CertificateThumbprint ?? '–' }}</dd>
          </template>
          <template v-if="machine.data.value?.CertificateLifetimeDays">
            <dt class="text-muted">Certificate lifetime</dt>
            <dd>{{ machine.data.value.CertificateLifetimeDays }} days</dd>
          </template>
          <template v-if="machine.data.value?.CertificateNotAfter">
            <dt class="text-muted">Certificate expires</dt>
            <dd><RelativeTime :value="machine.data.value.CertificateNotAfter" /></dd>
          </template>
          <template v-if="!federated">
            <dt class="text-muted">Last renewal</dt>
            <dd><RelativeTime :value="machine.data.value?.LastRenewalAt" /></dd>
          </template>
          <template v-if="machine.data.value?.TokenEndpoint">
            <dt class="text-muted">Token endpoint</dt>
            <dd class="font-mono text-xs break-all">{{ machine.data.value.TokenEndpoint }}</dd>
          </template>
        </dl>

        <section v-if="federated" aria-labelledby="federation-rules" class="space-y-2">
          <div class="flex items-center justify-between gap-2">
            <h3 id="federation-rules" class="text-xs font-semibold text-muted uppercase">Federation rules</h3>
            <span class="flex gap-1">
              <UButton
                label="Setup"
                icon="i-lucide-terminal"
                size="xs"
                color="neutral"
                variant="ghost"
                @click="setup = machine.data.value"
              />
              <UButton
                v-if="canEditRules"
                label="Edit rules"
                icon="i-lucide-pencil"
                size="xs"
                color="neutral"
                variant="outline"
                @click="editingRules = true"
              />
            </span>
          </div>
          <p class="text-xs text-muted">A platform token is exchanged when it matches one of the rules.</p>
          <ul class="space-y-2">
            <li
              v-for="(rule, index) in machine.data.value?.FederationRules ?? []"
              :key="index"
              class="space-y-1 rounded-md border border-default p-3 text-sm"
            >
              <div class="flex items-center gap-2">
                <span class="font-medium">Rule {{ index + 1 }}</span>
                <UBadge :label="rule.Issuer" color="neutral" variant="subtle" size="sm" class="font-mono" />
                <UBadge
                  v-if="missingIssuer(rule.Issuer)"
                  label="issuer deleted"
                  icon="i-lucide-triangle-alert"
                  color="warning"
                  variant="subtle"
                  size="sm"
                />
              </div>
              <dl class="grid grid-cols-[6rem_minmax(0,1fr)] gap-x-3 gap-y-1 text-xs">
                <dt class="text-muted">Audience</dt>
                <dd class="font-mono break-all">
                  {{ rule.Audience }}
                  <p v-if="otherAudience(rule)" class="mt-0.5 font-sans text-warning">
                    Not the token endpoint: request the platform token with exactly this audience, or change it with
                    Edit rules.
                  </p>
                </dd>
                <dt class="text-muted">Subject</dt>
                <dd class="font-mono break-all">{{ rule.Subject }}</dd>
                <template v-for="(values, claim) in rule.Claims" :key="claim">
                  <dt class="font-mono break-all text-muted">{{ claim }}</dt>
                  <dd class="font-mono break-all">{{ values.join(' or ') }}</dd>
                </template>
              </dl>
            </li>
          </ul>
        </section>
      </template>
    </div>

    <FederationRulesDialog
      v-if="machine.data.value && federated"
      v-model:open="editingRules"
      :machine="machine.data.value"
    />
    <FederatedSetupDialog :machine="setup" :title="`Set up ${id}`" @close="setup = undefined" />
  </DetailPanel>
</template>
