<script setup lang="ts">
import { computed, ref } from 'vue'
import { useQueryClient } from '@tanstack/vue-query'
import { useForm } from 'vee-validate'
import { z } from 'zod'
import {
  createView,
  hasErrorCode,
  isDeletedTarget,
  updateView,
  type AccessPointDeletion,
  type View,
  type ViewDeletion,
} from '@42for.net/2splatform.sdk'
import { useGetViews } from '@42for.net/2splatform.sdk/vue-query'
import { invalidateByPath } from '@42for.net/2splatform.sdk/vue-query'
import { viewNameSchema } from '@/forms/names.schema'
import { toTypedSchema } from '@/forms/typed-schema'
import { useStepUpStore } from '@/composables/useStepUp'
import { useTargetDeletion } from '@/composables/useTargetDeletion'
import { useContextStore } from '@/stores/context'
import { formatDate } from '@/utils/dates'
import type { DeletionTarget } from '@/utils/deletion'
import { errorMessage } from '@/utils/errors'
import { hasOtherView } from '@/utils/modeling'
import { defaultViewName, isDefaultView } from '@/utils/views'

// Views of the project (companion spec E5): registered views with description and creation, discovered views
// (Administrators, ?discover=true) with Register, create, edit description and compare. Administrators delete a view
// but the default one (424-390), and with Show deleted (?includeDeleted=true, a list of its own) see the deleted views
// with Restore and Delete now until their purge starts. Every other view list (the switcher, Modeling) leaves them out.
const context = useContextStore()
const queryClient = useQueryClient()
const toast = useToast()
const canAdmin = useCan('manageAccess')
const stepUp = useStepUpStore()
const deletion = useTargetDeletion()
const showDeleted = ref(false)

const views = useGetViews(
  () => context.org ?? '',
  () => context.project ?? '',
  () => ({ discover: canAdmin.value, ...(canAdmin.value && showDeleted.value ? { includeDeleted: true } : {}) }),
  { query: { enabled: () => !!context.project, meta: { silent: true } } },
)
const rows = computed(() => views.data.value ?? [])
const activeViews = computed(() => rows.value.filter((view) => !view.Deletion))

// Compare opens Compare views of the default view (this page has no view of its own) with the view of the row as ?to=.
// The default view's own row has nothing to compare with, and without another view it is the only row (424-64). Every
// member compares: Compare views is a tab of Modeling, which a Reader browses read-only (424-272).
const compareHint = computed(() =>
  hasOtherView(activeViews.value, defaultViewName)
    ? 'The other views are compared with this one'
    : 'The project has no other view to compare with',
)

const creating = ref(false)
const editing = ref<View>()
const description = ref('')
const formError = ref<string>()

const { defineField, errors, handleSubmit, isSubmitting, resetForm, setFieldError } = useForm({
  validationSchema: toTypedSchema(z.object({ name: viewNameSchema, description: z.string().max(500).optional() })),
  initialValues: { name: '', description: '' },
})
const [name, nameAttrs] = defineField('name')
const [newDescription] = defineField('description')

const refresh = () => invalidateByPath(queryClient, `/v1/${context.org}/${context.project}/views`)

const create = handleSubmit(async (values) => {
  formError.value = undefined
  try {
    await createView(context.org!, context.project!, {
      Name: values.name,
      Description: values.description || undefined,
    })
    creating.value = false
    resetForm()
    toast.add({ title: `View ${values.name} created`, color: 'success', icon: 'i-lucide-eye' })
    await refresh()
  } catch (error) {
    if (hasErrorCode(error, 'ViewExists')) {
      setFieldError('name', 'A view with this name already exists.')
    } else if (hasErrorCode(error, 'InvalidName')) {
      setFieldError('name', errorMessage(error))
    } else {
      formError.value = errorMessage(error)
    }
  }
})

async function save(view: View, text: string | undefined) {
  try {
    await updateView(context.org!, context.project!, view.Name!, { Description: text })
    editing.value = undefined
    toast.add({
      title: view.IsRegistered ? 'Description saved' : `View ${view.Name} registered`,
      color: 'success',
      icon: 'i-lucide-check',
    })
    await refresh()
  } catch (error) {
    toast.add({ title: 'The view was not saved', description: errorMessage(error), color: 'error' })
  }
}

function edit(view: View) {
  editing.value = view
  description.value = view.Description ?? ''
}

// Delete, and Delete now of a deleted view: the dialog opens for the view of the click after a recent sign-in is known.
const deletionTarget = ref<DeletionTarget>()
const deletionMode = ref<'delete' | 'purge'>('delete')
const deletionOpen = ref(false)
const restoring = ref<string>()

const viewTarget = (view: View): DeletionTarget => ({
  kind: 'View',
  org: context.org!,
  project: context.project!,
  view: view.Name!,
})

async function openDeletion(view: View, mode: 'delete' | 'purge') {
  const target = viewTarget(view)
  if ((await stepUp.ensureRecentSignIn()) && target.org === context.org && target.project === context.project) {
    deletionTarget.value = target
    deletionMode.value = mode
    deletionOpen.value = true
  }
}

async function deletionDone(result: AccessPointDeletion | ViewDeletion) {
  const target = deletionTarget.value
  if (!target) {
    return
  }
  if (deletionMode.value === 'purge') {
    await deletion.purgeRequested(target)
  } else {
    await deletion.viewDeleted(target, result as ViewDeletion)
  }
}

async function restoreView(view: View) {
  if (restoring.value || !(await stepUp.ensureRecentSignIn())) {
    return
  }
  restoring.value = view.Name
  try {
    await deletion.restore(viewTarget(view))
  } finally {
    restoring.value = undefined
  }
}

const purgeDay = (view: View) => (view.Deletion?.PurgeAfter ? formatDate(new Date(view.Deletion.PurgeAfter)) : '–')

// A view list into a deleted project answers 404 ProjectDeleted: the layout shows the deleted project instead.
const listError = computed(() => (isDeletedTarget(views.error.value) ? undefined : views.error.value))
</script>

<template>
  <UDashboardPanel id="views">
    <template #header>
      <AppNavbar title="Views">
        <template #right>
          <USwitch v-if="canAdmin" v-model="showDeleted" label="Show deleted" size="sm" />
          <UButton v-if="canAdmin" label="New view" icon="i-lucide-plus" @click="creating = true" />
        </template>
      </AppNavbar>
    </template>
    <template #body>
      <LoadingState v-if="views.isPending.value" />
      <ErrorState v-else-if="listError" :error="listError" @retry="views.refetch()" />
      <ul v-else class="divide-y divide-default rounded-md border border-default">
        <template v-for="view in rows" :key="view.Name">
          <li v-if="view.Deletion" class="flex flex-wrap items-center gap-3 px-4 py-3">
            <UIcon name="i-lucide-eye-off" class="size-4 text-muted" />
            <span class="font-medium text-muted">{{ view.Name }}</span>
            <UBadge label="deleted" color="error" variant="subtle" size="sm" />
            <span class="min-w-0 flex-1 text-sm text-muted">
              Deleted <RelativeTime :value="view.Deletion.DeletedAt" /> by
              <AuditActorLink :actor="view.Deletion.DeletedBy" subtle />. Restorable until {{ purgeDay(view) }}.
            </span>
            <span class="flex gap-1">
              <UButton
                label="Restore"
                icon="i-lucide-undo-2"
                size="xs"
                color="neutral"
                variant="outline"
                :aria-label="`Restore view ${view.Name}`"
                :loading="restoring === view.Name"
                :disabled="!!restoring && restoring !== view.Name"
                @click="restoreView(view)"
              />
              <UButton
                label="Delete now"
                size="xs"
                color="error"
                variant="ghost"
                @click="openDeletion(view, 'purge')"
              />
            </span>
          </li>
          <li v-else class="flex flex-wrap items-center gap-3 px-4 py-3">
            <UIcon name="i-lucide-eye" class="size-4 text-muted" />
            <RouterLink
              :to="`/${context.org}/${context.project}/${view.Name}/annotations`"
              class="font-medium hover:underline"
              >{{ view.Name }}</RouterLink
            >
            <UBadge v-if="view.IsDefault" label="production" color="primary" variant="subtle" size="sm" />
            <UBadge v-if="!view.IsRegistered" label="discovered" color="warning" variant="subtle" size="sm" />
            <span class="min-w-0 flex-1 truncate text-sm text-muted">{{ view.Description }}</span>
            <RelativeTime v-if="view.Created" :value="view.Created.At" class="text-xs text-dimmed" />
            <span class="flex gap-1">
              <UTooltip :text="compareHint" :disabled="!isDefaultView(view.Name)">
                <UButton
                  :to="`/${context.org}/${context.project}/${defaultViewName}/modeling/compare?to=${view.Name}`"
                  :disabled="isDefaultView(view.Name)"
                  label="Compare"
                  size="xs"
                  color="neutral"
                  variant="ghost"
                />
              </UTooltip>
              <template v-if="canAdmin">
                <UButton
                  v-if="!view.IsRegistered"
                  label="Register"
                  size="xs"
                  color="neutral"
                  variant="outline"
                  @click="save(view, view.Description)"
                />
                <UButton v-else label="Edit" size="xs" color="neutral" variant="ghost" @click="edit(view)" />
                <UButton
                  v-if="!isDefaultView(view.Name)"
                  label="Delete"
                  size="xs"
                  color="error"
                  variant="ghost"
                  :aria-label="`Delete view ${view.Name}`"
                  @click="openDeletion(view, 'delete')"
                />
              </template>
            </span>
          </li>
        </template>
      </ul>

      <DeletionDialog
        v-if="deletionTarget"
        v-model:open="deletionOpen"
        :target="deletionTarget"
        :mode="deletionMode"
        @done="deletionDone"
      />

      <UModal
        v-model:open="creating"
        title="New view"
        description="A view is a separate catalog of annotations and configurations in the project."
      >
        <template #body>
          <form class="space-y-4" novalidate @submit="create">
            <UFormField label="Name" required :error="errors.name">
              <UInput v-model="name" v-bind="nameAttrs" class="w-full" autofocus autocomplete="off" />
            </UFormField>
            <UFormField label="Description" :error="errors.description">
              <UTextarea v-model="newDescription" class="w-full" autoresize />
            </UFormField>
            <UAlert v-if="formError" color="error" variant="subtle" :description="formError" />
            <div class="flex justify-end gap-2">
              <UButton label="Cancel" color="neutral" variant="ghost" @click="creating = false" />
              <UButton type="submit" label="Create view" :loading="isSubmitting" />
            </div>
          </form>
        </template>
      </UModal>

      <UModal
        :open="!!editing"
        :title="`Edit ${editing?.Name}`"
        @update:open="(value) => !value && (editing = undefined)"
      >
        <template #body>
          <form class="space-y-4" @submit.prevent="save(editing!, description)">
            <UFormField label="Description">
              <UTextarea v-model="description" class="w-full" autoresize autofocus />
            </UFormField>
            <div class="flex justify-end gap-2">
              <UButton label="Cancel" color="neutral" variant="ghost" @click="editing = undefined" />
              <UButton type="submit" label="Save" />
            </div>
          </form>
        </template>
      </UModal>
    </template>
  </UDashboardPanel>
</template>
