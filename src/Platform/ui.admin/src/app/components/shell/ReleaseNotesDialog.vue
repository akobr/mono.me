<script setup lang="ts">
/**
 * "What's new": the short release notes of the version this tab runs, with a link to the notes of every version on
 * 42for.net (424-367). Opened from the version in the sidebar footer, the command palette and the user menu.
 */
import { computed } from 'vue'
import { useBootState } from '@/boot/state'
import { formatDateParts } from '@/utils/dates'
import { latestRelease, releaseNotesUrl } from '@/utils/release-notes'

const { open } = useReleaseNotes()
const boot = useBootState()

const released = computed(() => {
  const [year, month, day] = latestRelease.date.split('-').map(Number)
  return formatDateParts(year!, month!, day!)
})

// The version names the release; the build names the deployment, which also changes between two releases.
const build = computed(() => boot.value.config?.release?.slice(0, 7))
const description = computed(() => `Released on ${released.value}${build.value ? ` · build ${build.value}` : ''}`)
</script>

<template>
  <UModal
    v-model:open="open"
    :title="`What's new in ${latestRelease.version}`"
    :description="description"
    :ui="{ content: 'max-w-lg' }"
  >
    <template #body>
      <div class="space-y-4 text-sm" data-release-notes>
        <p>{{ latestRelease.summary }}</p>
        <ul class="list-disc space-y-1.5 ps-5 text-muted">
          <li v-for="highlight in latestRelease.highlights" :key="highlight">{{ highlight }}</li>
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
