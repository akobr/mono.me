<script setup lang="ts">
/**
 * The lower left corner of the sidebar (424-367): the name of the environment, as before, or in production the version
 * of the app, which opens "What's new".
 */
import { computed } from 'vue'
import { isProductionEnvironment } from '@/boot/app-config'
import { useBootState } from '@/boot/state'

defineProps<{ collapsed: boolean }>()

const boot = useBootState()
const releaseNotes = useReleaseNotes()

const environment = computed(() => boot.value.config?.environmentName)
const production = computed(() => isProductionEnvironment(boot.value.config))
const version = __APP_VERSION__
</script>

<template>
  <!-- One root, only when there is something to show: the non-production rail stays as it was. -->
  <div
    v-if="production || (environment && !collapsed)"
    class="flex min-w-0 flex-wrap items-center gap-1"
    :class="{ 'flex-col': collapsed }"
    data-sidebar-release
  >
    <template v-if="production">
      <UTooltip
        v-if="collapsed"
        :text="`What's new in ${version}`"
        :content="{ side: 'right' }"
        :delay-duration="0"
      >
        <UButton
          icon="i-lucide-gift"
          color="neutral"
          variant="ghost"
          square
          :aria-label="`Version ${version}, what's new`"
          @click="releaseNotes.show()"
        />
      </UTooltip>
      <UTooltip v-else :text="`What's new in ${version}`">
        <UButton
          :label="`v${version}`"
          color="neutral"
          variant="subtle"
          size="xs"
          :aria-label="`v${version}, what's new`"
          @click="releaseNotes.show()"
        />
      </UTooltip>
    </template>
    <UBadge v-else :label="environment" color="neutral" variant="subtle" size="sm" />
  </div>
</template>
