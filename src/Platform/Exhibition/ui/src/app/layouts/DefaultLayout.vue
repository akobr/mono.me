<script setup lang="ts">
import { watch } from 'vue'
import { useBannerStore } from '@/stores/banners'
import { useSessionStore } from '@/stores/session'
import { sessionTexts, wizardLocation } from '@/utils/wizard'

/**
 * The frame of every page: the header, the global banners under it, the page and a footer. The notice of a session
 * that ended is a banner: it never redirects, and its button leads to the account step of the wizard, where the
 * sign-in buttons are. ChangeAnnouncer is the live region that tells a screen reader what a poll changed.
 */
const session = useSessionStore()
const banners = useBannerStore()
const texts = sessionTexts.signedOutNotice

watch(
  () => session.notice,
  (notice) => {
    if (notice !== 'sessionEnded') {
      banners.hide('session')
      return
    }

    banners.show({
      id: 'session',
      title: texts.title,
      description: texts.text,
      icon: 'i-lucide-log-out',
      color: 'warning',
      actions: [
        { label: texts.action, to: wizardLocation('account'), onClick: () => session.dismissNotice() },
        { label: texts.dismiss, onClick: () => session.dismissNotice() },
      ],
    })
  },
  { immediate: true },
)
</script>

<template>
  <div class="flex min-h-dvh flex-col">
    <a
      href="#main"
      class="sr-only rounded-md bg-default px-3 py-2 text-sm font-medium focus:not-sr-only focus:absolute focus:start-2 focus:top-2 focus:z-50 focus:outline-2 focus:outline-primary"
    >
      Skip to the content
    </a>
    <AppHeader />
    <GlobalBanner />
    <ChangeAnnouncer />
    <main id="main" tabindex="-1" class="flex-1 outline-none">
      <UContainer class="py-6 sm:py-8">
        <slot />
      </UContainer>
    </main>
    <AppFooter />
  </div>
</template>
