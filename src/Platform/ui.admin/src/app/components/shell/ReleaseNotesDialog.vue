<script setup lang="ts">
/**
 * "What's new": the short release notes of the version this tab runs, with a link to the notes of every version on
 * 42for.net (424-367). Opened from the version in the sidebar footer, the command palette and the user menu. When a
 * newer build is deployed, it says so first, with Reload.
 */
import { computed } from 'vue'
import { useBootState } from '@/boot/state'
import { useAppUpdateStore } from '@/stores/app-update'
import { formatDateParts } from '@/utils/dates'
import { highlightParts, latestRelease, releaseNotesUrl } from '@/utils/release-notes'

const { open } = useReleaseNotes()
const boot = useBootState()
const update = useAppUpdateStore()

const released = computed(() => {
  const [year, month, day] = latestRelease.date.split('-').map(Number)
  return formatDateParts(year!, month!, day!)
})

// The version names the release; the build names the deployment, which also changes between two releases.
const build = computed(() => boot.value.config?.release?.slice(0, 7))
const description = computed(() => `Released on ${released.value}${build.value ? ` · build ${build.value}` : ''}`)

const highlights = latestRelease.highlights.map(highlightParts)

const newerVersion = computed(() => {
  const version = update.available?.version
  return version && version !== latestRelease.version ? version : undefined
})
</script>

<template>
  <UModal
    v-model:open="open"
    :title="`What's new in ${latestRelease.version}`"
    :description="description"
    :ui="{ content: 'max-w-lg' }"
  >
    <template #body>
      <UAlert
        v-if="update.available"
        class="mb-4"
        color="primary"
        variant="subtle"
        icon="i-lucide-circle-arrow-up"
        title="A new version is available"
        :description="`Reload to get ${newerVersion ?? 'it'} and to see what is new in it.`"
        :actions="[{ label: 'Reload', icon: 'i-lucide-refresh-cw', color: 'primary', onClick: update.reload }]"
        data-app-update-alert
      />
      <div class="space-y-4 text-sm" data-release-notes>
        <p>{{ latestRelease.summary }}</p>
        <ul class="list-disc space-y-1.5 ps-5 text-muted">
          <li v-for="highlight in highlights" :key="highlight.text">
            {{ highlight.text }}
            <!-- The picture opens at full size in a new tab; it loads only when the dialog shows it. -->
            <a
              v-if="highlight.image"
              :href="highlight.image"
              target="_blank"
              rel="noopener"
              class="mt-2 block"
              :aria-label="`${highlight.alt} (full size)`"
              data-release-image
            >
              <img
                :src="highlight.image"
                :alt="highlight.alt"
                loading="lazy"
                class="w-full rounded-md border border-default"
              />
            </a>
          </li>
        </ul>
      </div>
    </template>

    <template #footer>
      <UButton
        :to="releaseNotesUrl"
        target="_blank"
        label="All release notes"
        trailing-icon="i-lucide-external-link"
        color="primary"
        variant="link"
        class="px-0"
      />
    </template>
  </UModal>
</template>
