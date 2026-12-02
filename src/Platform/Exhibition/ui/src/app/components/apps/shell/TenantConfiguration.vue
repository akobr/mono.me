<script setup lang="ts">
import { computed, ref, useId } from 'vue'
import { keepPreviousData, useQuery } from '@tanstack/vue-query'
import { appClient } from '@/api/apps'
import type { TenantView } from '@/api/app-schemas'
import { useTick } from '@/composables/useTick'
import type { AppFeed } from '@/stores/app-feeds'
import { shellTexts } from '@/utils/shell-texts'
import { formatAgo } from '@/utils/values'

/**
 * "The configuration as read" (spec 5.5): the resolved document of the tenant as the application last read it, on
 * demand. Nothing is asked until the visitor opens it. While it is open it follows the tenant: another tenant, or a
 * new tag of what was read, asks again and shows the document of before meanwhile. The application answers from its
 * own snapshot, so this never costs a read of the platform.
 */
const props = defineProps<{ feed: AppFeed; tenant: TenantView }>()

const texts = shellTexts.configuration
const client = appClient(props.feed.app)
const open = ref(false)
const panelId = useId()
const tick = useTick()

const query = useQuery({
  queryKey: computed(() => ['exhibition', props.feed.app, 'configuration', props.tenant.key, props.tenant.read.etag]),
  queryFn: () => client.getConfiguration(props.tenant.key),
  enabled: open,
  placeholderData: keepPreviousData,
  staleTime: 0,
  retry: false,
})

// A document of another tenant is never shown under this tenant's name.
const answer = computed(() => (query.data.value?.key === props.tenant.key ? query.data.value : undefined))

/** The document as JSON text: it goes into the page as text, whatever it holds. */
const documentText = computed(() => (answer.value ? JSON.stringify(answer.value.content, null, 2) : ''))

const readAgo = computed(() => {
  void tick.value
  const now = props.feed.serverNow()
  return answer.value && now !== undefined ? formatAgo(now - Date.parse(answer.value.readAt)) : undefined
})
</script>

<template>
  <AppPanel
    :title="texts.heading"
    :description="texts.lead"
    icon="i-lucide-file-json-2"
    data-test="tenant-configuration"
  >
    <div class="flex flex-wrap gap-2">
      <UButton
        :label="open ? texts.hide : texts.show"
        :trailing-icon="open ? 'i-lucide-chevron-up' : 'i-lucide-chevron-down'"
        color="neutral"
        variant="outline"
        size="sm"
        :aria-expanded="open"
        :aria-controls="panelId"
        data-test="configuration-toggle"
        @click="open = !open"
      />
      <UButton
        v-if="open && (answer || query.isError.value)"
        :label="texts.again"
        icon="i-lucide-rotate-cw"
        color="neutral"
        variant="ghost"
        size="sm"
        :loading="query.isFetching.value"
        @click="query.refetch()"
      />
    </div>

    <div :id="panelId">
      <div v-if="open" class="mt-3 space-y-3">
        <ErrorState
          v-if="query.isError.value && !answer"
          compact
          :error="query.error.value"
          :title="texts.failed"
          @retry="query.refetch()"
        />

        <LoadingState v-else-if="!answer" :label="texts.loading" class="py-6" />

        <template v-else>
          <dl class="flex flex-wrap gap-x-5 gap-y-1 text-xs">
            <div class="flex gap-1.5">
              <dt class="text-muted">{{ texts.version }}</dt>
              <dd class="font-medium text-highlighted">{{ answer.version }}</dd>
            </div>
            <div v-if="answer.etag" class="flex min-w-0 gap-1.5">
              <dt class="text-muted">{{ texts.etag }}</dt>
              <dd class="break-all font-mono text-highlighted">{{ answer.etag }}</dd>
            </div>
            <div v-if="readAgo" class="flex gap-1.5">
              <dt class="text-muted">{{ texts.readAt }}</dt>
              <dd class="font-medium text-highlighted">{{ readAgo }}</dd>
            </div>
          </dl>
          <p v-if="answer.stale" class="flex items-center gap-1.5 text-xs font-medium text-warning">
            <UIcon name="i-lucide-triangle-alert" class="size-3.5 shrink-0" aria-hidden="true" />
            {{ texts.stale }}
          </p>
          <!-- Scrolls inside itself, so the keyboard must reach it. -->
          <pre
            tabindex="0"
            role="region"
            :aria-label="texts.document"
            class="max-h-96 overflow-auto rounded-lg bg-elevated p-3 font-mono text-xs leading-5 text-highlighted outline-offset-2 focus-visible:outline-2 focus-visible:outline-primary"
            data-test="configuration-document"
            >{{ documentText }}</pre>
        </template>
      </div>
    </div>
  </AppPanel>
</template>
