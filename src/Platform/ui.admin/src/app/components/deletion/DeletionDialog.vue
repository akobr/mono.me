<script setup lang="ts">
import { computed, ref, shallowRef, watch } from 'vue'
import { useForm } from 'vee-validate'
import {
  deleteAccessPoint,
  deleteView,
  getAccessPointDeletionPreview,
  getViewDeletionPreview,
  isAborted,
  purgeAccessPoint,
  purgeView,
  type AccessPointDeletion,
  type DeletionPreview,
  type ViewDeletion,
} from '@42for.net/2splatform.sdk'
import { confirmationSchema } from '@/forms/deletion.schema'
import { toTypedSchema } from '@/forms/typed-schema'
import { useDirtySource } from '@/composables/useUnsavedChanges'
import {
  accessPointKeyOf,
  confirmationNameOf,
  deletionErrorMessage,
  kindNoun,
  type DeletionTarget,
} from '@/utils/deletion'
import { describeError } from '@/utils/errors'

/**
 * The deletion of an organization, a project or a view, and "Delete now" of a deleted one (424-390, spec section 19).
 * Delete shows what goes (the API's preview: for an organization every project of it, members or not) and asks for the
 * name once more; Delete now asks for the name, then the purge starts. The callers check the recent sign-in before they
 * open it (stepUp.ensureRecentSignIn), so the sign-in's redirect never loses the typed name; a 401 StepUpRequired still
 * opens "Confirm it's you", and the write is not repeated after it. The typed confirmation keeps the shape of
 * ConfirmDialog: the label "Type <name> to confirm", the name as the placeholder, the button disabled until it matches,
 * Enter to confirm (the automation's ConfirmDialog page object reads it so).
 */
const props = withDefaults(
  defineProps<{
    target: DeletionTarget
    /** delete: the target is deleted (restorable); purge: a deleted target is purged at once ("Delete now"). */
    mode?: 'delete' | 'purge'
    /** For "Delete now" of an organization: the projects its deletion removes, as the deletion lists them. */
    projects?: string[]
    /** One more sentence of the description, such as the unsaved changes the page loses. */
    note?: string
  }>(),
  { mode: 'delete', projects: undefined, note: undefined },
)

const emit = defineEmits<{ done: [result: AccessPointDeletion | ViewDeletion] }>()
const open = defineModel<boolean>('open', { default: false })

/** The target of the click: it stays while the dialog is open, whatever the page does meanwhile. */
const opened = shallowRef<{ target: DeletionTarget; mode: 'delete' | 'purge'; projects?: string[] }>({
  target: props.target,
  mode: props.mode,
  projects: props.projects,
})
const name = computed(() => confirmationNameOf(opened.value.target))
const noun = computed(() => kindNoun(opened.value.target.kind))
const purging = computed(() => opened.value.mode === 'purge')

const { defineField, errors, handleSubmit, isSubmitting, resetForm, submitCount } = useForm({
  validationSchema: computed(() => toTypedSchema(confirmationSchema(name.value))),
  initialValues: { confirm: '' },
})
const [confirm] = defineField('confirm')

const preview = shallowRef<DeletionPreview>()
const previewError = shallowRef<unknown>()
const loadingPreview = ref(false)
const failure = ref<string>()
let controller: AbortController | undefined

async function loadPreview(target: DeletionTarget): Promise<void> {
  controller?.abort()
  controller = new AbortController()
  const signal = controller.signal
  preview.value = undefined
  previewError.value = undefined
  loadingPreview.value = true
  try {
    const answer =
      target.kind === 'View'
        ? await getViewDeletionPreview(target.org, target.project!, target.view!, { signal })
        : await getAccessPointDeletionPreview(accessPointKeyOf(target), { signal })
    if (!signal.aborted) {
      preview.value = answer
    }
  } catch (error) {
    if (!isAborted(error) && !signal.aborted) {
      previewError.value = error
    }
  } finally {
    if (!signal.aborted) {
      loadingPreview.value = false
    }
  }
}

watch(
  open,
  (value) => {
    if (!value) {
      controller?.abort()
      return
    }
    opened.value = { target: props.target, mode: props.mode, projects: props.projects }
    failure.value = undefined
    resetForm({ values: { confirm: '' } })
    if (props.mode === 'delete') {
      void loadPreview(props.target)
    } else {
      preview.value = undefined
      previewError.value = undefined
    }
  },
  { immediate: true },
)

const title = computed(() => (purging.value ? `Delete ${name.value} now?` : `Delete ${name.value}?`))
const confirmLabel = computed(() => (purging.value ? 'Delete now' : `Delete ${noun.value}`))

const description = computed(() => {
  const target = opened.value.target
  const text = purging.value
    ? `Its purge starts within a minute and cannot be undone: everything in the ${noun.value} is removed for good.`
    : target.kind === 'Organization'
      ? 'The organization and every project in it are gone for everyone at once. Its Owners can restore it until the purge starts; then everything in it is removed for good.'
      : target.kind === 'Project'
        ? 'The project is gone for everyone at once. Its Owners and the Owners of the organization can restore it until the purge starts; then everything in it is removed for good.'
        : 'The view is gone for everyone at once. Administrators of the project can restore it on Views until the purge starts; then its annotations, configurations and values are removed for good.'
  return props.note ? `${text} ${props.note}` : text
})

/** The projects the warning lists: the preview's for a delete, the deletion's for "Delete now". */
const listedProjects = computed(() =>
  opened.value.target.kind !== 'Organization'
    ? []
    : purging.value
      ? (opened.value.projects ?? [])
      : (preview.value?.Projects ?? []),
)

const plural = (count: number, one: string, many = `${one}s`) => `${count} ${count === 1 ? one : many}`

/** The counts of the preview that are not zero; the views always (a project has at least its default view). */
const counts = computed(() => {
  const value = preview.value
  if (!value) {
    return []
  }
  const kind = opened.value.target.kind
  return [
    kind !== 'View' ? plural(value.Views ?? 0, 'view') : undefined,
    plural(value.Annotations ?? 0, 'annotation'),
    plural(value.Configurations ?? 0, 'configuration'),
    value.KeyValues ? plural(value.KeyValues, 'value') : undefined,
    value.Secrets ? plural(value.Secrets, 'secret') : undefined,
    value.Machines ? plural(value.Machines, 'machine') : undefined,
    value.Members ? plural(value.Members, 'member') : undefined,
    value.Invitations ? plural(value.Invitations, 'pending invitation') : undefined,
  ].filter((entry): entry is string => !!entry)
})

// As ConfirmDialog: the button waits for the exact name; the schema checks it again on submit (Enter).
const matches = computed(() => (confirm.value ?? '').trim() === name.value)
const ready = computed(() => matches.value && !isSubmitting.value)
// The typed name is input that a sign-in's redirect would lose (the step-up's warning).
useDirtySource(() => open.value && !!confirm.value)

const submit = handleSubmit(async () => {
  const { target, mode } = opened.value
  const typed = name.value
  failure.value = undefined
  try {
    let result: AccessPointDeletion | ViewDeletion
    if (target.kind === 'View') {
      result =
        mode === 'purge'
          ? await purgeView(target.org, target.project!, target.view!, { confirm: typed })
          : await deleteView(target.org, target.project!, target.view!, { confirm: typed })
    } else {
      const key = accessPointKeyOf(target)
      result =
        mode === 'purge'
          ? await purgeAccessPoint(key, { confirm: typed })
          : await deleteAccessPoint(key, { confirm: typed })
    }
    open.value = false
    emit('done', result)
  } catch (error) {
    failure.value = deletionErrorMessage(error, target)
  }
})
</script>

<template>
  <UModal v-model:open="open" :title="title" :description="description" :ui="{ footer: 'justify-end' }">
    <template #body>
      <div class="space-y-4">
        <template v-if="!purging">
          <LoadingState v-if="loadingPreview" />
          <UAlert
            v-else-if="previewError"
            color="warning"
            variant="subtle"
            icon="i-lucide-triangle-alert"
            title="What would be deleted could not be counted"
            :description="describeError(previewError).message"
          />
          <div v-else-if="counts.length" class="space-y-1">
            <p class="text-sm font-medium text-highlighted">It deletes</p>
            <ul class="flex flex-wrap gap-x-4 gap-y-1 text-sm text-muted">
              <li v-for="count in counts" :key="count">{{ count }}</li>
            </ul>
          </div>
        </template>

        <UAlert
          v-if="listedProjects.length"
          color="warning"
          variant="subtle"
          icon="i-lucide-folder-x"
          :title="`Every project of the organization goes with it (${listedProjects.length})`"
        >
          <template #description>
            <ul class="mt-1 max-h-40 space-y-0.5 overflow-y-auto font-mono text-xs">
              <li v-for="project in listedProjects" :key="project">{{ project }}</li>
            </ul>
          </template>
        </UAlert>

        <form novalidate @submit.prevent="submit">
          <UFormField
            :label="`Type ${name} to confirm`"
            :error="submitCount > 0 && !isSubmitting ? errors.confirm : undefined"
          >
            <UInput
              v-model="confirm"
              class="w-full font-mono"
              autocomplete="off"
              :placeholder="name"
              @keydown.enter.prevent="submit"
            />
          </UFormField>
        </form>

        <UAlert v-if="failure" color="error" variant="subtle" icon="i-lucide-circle-x" :description="failure" />
      </div>
    </template>
    <template #footer>
      <UButton label="Cancel" color="neutral" variant="ghost" @click="open = false" />
      <UButton :label="confirmLabel" color="error" :disabled="!ready" :loading="isSubmitting" @click="submit" />
    </template>
  </UModal>
</template>
