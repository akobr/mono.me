<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useForm } from 'vee-validate'
import { hasErrorCode, isConflict, setKeyValue, type KeyValue, type KeyValueProtection } from '@42for.net/2splatform.sdk'
import { encryptForRecipients, getHyokPlace } from '@42for.net/2splatform.sdk/hyok'
import { keyValueFormSchema, type KeyValueForm } from '@/forms/key-value.schema'
import { toTypedSchema } from '@/forms/typed-schema'
import { isSignInStale, useStepUpStore } from '@/composables/useStepUp'
import { useDirtySource } from '@/composables/useUnsavedChanges'
import { useUsableLevels } from '@/composables/useUsableLevels'
import { useKeyValuePolicy, useRecipients } from '@/queries/scope'
import { useContextStore } from '@/stores/context'
import { errorMessage } from '@/utils/errors'
import { contentTypes, isClientEncrypted, isSecretLevel, levelMeta, levels, secretReferenceContentType } from '@/utils/key-values'
import { isFeatureRefusal } from '@/utils/organization-features'

/**
 * New pair (spec 29.3): key, level (from the policy's allowed levels), value and content type. A HYOK value is
 * encrypted in the browser for the enabled recipients before it leaves; the plaintext is never sent. A secret level
 * asks the person to confirm it is them first when the sign-in is about to be too old to save it (424-264). A level
 * that the deployment doesn't offer or the plan of the organization doesn't include can't be picked (424-458).
 */
const open = defineModel<boolean>('open', { default: false })
const emit = defineEmits<{ created: [pair: KeyValue] }>()

const context = useContextStore()
const policy = useKeyValuePolicy()
const recipients = useRecipients()
const canSecrets = useCan('secrets')
const stepUp = useStepUpStore()

const allowed = computed<KeyValueProtection[]>(() => {
  const fromPolicy = (policy.data.value?.AllowedProtections ?? ['Public', 'Standard']) as KeyValueProtection[]
  return levels.filter((level) => fromPolicy.includes(level) && (level === 'Public' || canSecrets.value))
})
const { isUsable, restriction, reasonsOf } = useUsableLevels()
const levelItems = computed(() =>
  allowed.value.map((level) => ({
    label: levelMeta[level].label,
    value: level,
    description: levelMeta[level].description,
    ...restriction(level),
  })),
)
const levelReasons = computed(() => reasonsOf(allowed.value))
const secretChoices = computed(() => allowed.value.filter(isSecretLevel))
/** The project allows secrets, but none of its levels can be used now. */
const noUsableSecret = computed(() => secretChoices.value.length > 0 && !secretChoices.value.some(isUsable))

const { defineField, errors, handleSubmit, isSubmitting, resetForm, setFieldError, values } = useForm({
  validationSchema: toTypedSchema(keyValueFormSchema),
  initialValues: { key: '', protection: 'Public', value: '', contentType: 'text/plain' } satisfies KeyValueForm,
})
const [key, keyAttrs] = defineField('key')
const [protection] = defineField('protection')
const [value, valueAttrs] = defineField('value')
const [contentType] = defineField('contentType')
const levelDescription = computed(() => levelMeta[(protection.value ?? 'Public') as KeyValueProtection]?.description)
const formError = ref<string>()
const secretDefault = ref(false)

watch(open, (isOpen) => {
  if (isOpen) {
    resetForm()
    secretDefault.value = false
    formError.value = undefined
  }
})

// "Secret" picks the project's default secret level; the level select narrows it further.
watch(secretDefault, (secret) => {
  const fallback = (policy.data.value?.DefaultSecretProtection ?? 'Standard') as KeyValueProtection
  const usable = secretChoices.value.filter(isUsable)
  protection.value = secret ? (usable.includes(fallback) ? fallback : (usable[0] ?? 'Public')) : 'Public'
})

// The typed key and value, which the step-up's confirmation says its sign-in loses.
useDirtySource(() => open.value && (!!values.key?.trim() || !!values.value))

// Before the secret is typed: the redirect of the step-up would lose it. The confirmation opens only while the same
// opening of the dialog still has a secret level once the sign-in was checked (that check may wait for a token).
let session = 0
watch(open, () => session++)
watch(protection, async (level) => {
  if (!open.value || !isSecretLevel(level)) {
    return
  }
  const asked = session
  if ((await isSignInStale()) && open.value && asked === session && isSecretLevel(protection.value)) {
    void stepUp.ask()
  }
})

const isReference = computed(() => values.contentType === secretReferenceContentType)
const hyokRecipients = computed(() => (recipients.data.value ?? []).filter((recipient) => recipient.IsEnabled !== false))

const onSubmit = handleSubmit(async (form) => {
  formError.value = undefined
  if (!context.scope) {
    return
  }

  if (isReference.value && form.protection !== 'Public') {
    setFieldError('contentType', 'A reference is a public pair; the platform never resolves it.')
    return
  }

  if (isClientEncrypted(form.protection) && hyokRecipients.value.length === 0) {
    setFieldError('protection', 'The project has no enabled recipient; add one in the Secrets section of Settings.')
    return
  }

  try {
    let sent = form.value
    if (isClientEncrypted(form.protection)) {
      const { org, project, view } = context.scope
      sent = await encryptForRecipients(form.value, hyokRecipients.value, getHyokPlace(org, project, view, form.key), form.contentType || 'text/plain')
    }

    const pair = await setKeyValue(context.scope.org, context.scope.project, context.scope.view, form.key, {
      Protection: form.protection as KeyValueProtection,
      Value: sent,
      ContentType: form.contentType || undefined,
      ExpectedVersion: 0,
    })
    open.value = false
    emit('created', pair)
  } catch (error) {
    if (hasErrorCode(error, 'KeyValueVersionMismatch')) {
      setFieldError('key', 'This key exists already; open it to change its value.')
    } else if (hasErrorCode(error, 'ProtectionNotAllowed')) {
      setFieldError('protection', `${error.message} Allow it in the Secrets section of Settings.`)
    } else if (isFeatureRefusal(error)) {
      setFieldError('protection', errorMessage(error))
    } else if (hasErrorCode(error, 'InvalidContentType')) {
      setFieldError('contentType', error.message)
    } else if (hasErrorCode(error, 'InvalidSecretReference') || hasErrorCode(error, 'InvalidKey') || hasErrorCode(error, 'ValueRequired') || hasErrorCode(error, 'ValueTooLarge')) {
      setFieldError(hasErrorCode(error, 'InvalidKey') ? 'key' : 'value', error.message)
    } else if (isConflict(error)) {
      formError.value = errorMessage(error)
    } else {
      formError.value = errorMessage(error)
    }
  }
})
</script>

<template>
  <UModal v-model:open="open" class="ph-no-capture" title="New key" :description="`In ${context.org}/${context.project}, view ${context.view}.`">
    <template #body>
      <form id="key-value-create" class="space-y-4" novalidate @submit="onSubmit">
        <UFormField label="Key" name="key" required :error="errors.key" help="Dot-separated, for example db.password.">
          <UInput v-model="key" v-bind="keyAttrs" class="w-full font-mono" autocomplete="off" autofocus placeholder="db.password" />
        </UFormField>

        <div class="flex flex-wrap items-end gap-3">
          <USwitch
            v-model="secretDefault"
            label="Secret"
            :disabled="noUsableSecret"
            :description="
              noUsableSecret
                ? 'No secret level of the project can be used now. The levels below say why.'
                : 'The project\'s default secret level.'
            "
          />
        </div>
        <!-- the prop makes the help describe the select, the slot shows it -->
        <UFormField label="Level" name="protection" :error="errors.protection" :help="levelDescription">
          <USelect v-model="protection" :items="levelItems" class="w-48" aria-label="Protection level" />
          <template #help>
            {{ levelDescription }}
            <span v-if="isClientEncrypted(protection)">
              Encrypted in your browser for {{ hyokRecipients.length }} recipient(s).
            </span>
            <p v-for="reason in levelReasons" :key="reason" class="mt-1">{{ reason }}</p>
          </template>
        </UFormField>

        <UFormField label="Content type" name="contentType" :error="errors.contentType">
          <USelect v-model="contentType" :items="[...contentTypes]" class="w-full max-w-xs" />
        </UFormField>

        <UFormField label="Value" name="value" :error="errors.value" :help="isReference ? 'kv://<vault>/<name> or https://<vault>.vault.azure.net/secrets/<name>' : undefined">
          <UTextarea
            v-model="value"
            v-bind="valueAttrs"
            class="w-full font-mono"
            :rows="isSecretLevel(protection) ? 2 : 4"
            autocomplete="off"
            :placeholder="isReference ? 'kv://my-vault/db-password' : ''"
          />
        </UFormField>

        <UAlert v-if="formError" color="error" variant="subtle" icon="i-lucide-circle-alert" :description="formError" />
      </form>
    </template>
    <template #footer>
      <div class="flex w-full justify-end gap-2">
        <UButton label="Cancel" color="neutral" variant="ghost" @click="open = false" />
        <UButton type="submit" form="key-value-create" label="Create" icon="i-lucide-plus" :loading="isSubmitting" />
      </div>
    </template>
  </UModal>
</template>
