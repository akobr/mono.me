<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import type { NavigationMenuItem } from '@nuxt/ui'
import { useSessionStore } from '@/stores/session'
import { sessionTexts, wizardLocation } from '@/utils/wizard'

/**
 * The header of every page: the name, the way to the wizard, the applications, the scenarios and the admin UI, who
 * is signed in, and Sign out. On a phone the links, the person and Sign out move into the menu behind the toggle.
 * It has no sign-in button: only the wizard starts a sign-in, so a signed-out visitor gets a link to its account step.
 */
const session = useSessionStore()

const links = computed<NavigationMenuItem[]>(() => [
  // The wizard is every address of "/", whatever its step; the other pages own what is below them.
  { label: 'Wizard', icon: 'i-lucide-wand-sparkles', to: '/', exact: true },
  { label: 'Applications', icon: 'i-lucide-layout-grid', to: '/apps' },
  { label: 'Scenarios', icon: 'i-lucide-clapperboard', to: '/scenarios' },
  // The stage for a member, the admin UI itself for everyone else; it signs people in by itself.
  { label: 'Admin UI', icon: 'i-lucide-settings-2', to: session.adminHome, target: '_blank' },
])

const accountStep = wizardLocation('account')

// The menu of a phone closes when a link of it led somewhere. A dialog then gives the focus back to the button that
// opened it, which would take it away from what the visitor just went to: the router moves the focus to a new page
// (router/page-title.ts), and the menu holds it meanwhile. So after a link the focus goes to the page, and to the
// button otherwise (Escape, the close button).
const route = useRoute()
const menuOpen = ref(false)
let openedAt: string | undefined

watch(menuOpen, (open) => {
  if (open) {
    openedAt = route.fullPath
  }
})

function focusAfterMenu(event: Event): void {
  if (route.fullPath !== openedAt) {
    event.preventDefault()
    document.getElementById('main')?.focus({ preventScroll: true })
  }
}
</script>

<template>
  <UHeader
    v-model:open="menuOpen"
    to="/"
    title="2S Exhibition"
    :menu="{ content: { onCloseAutoFocus: focusAfterMenu } }"
  >
    <template #title>
      <img src="@/assets/images/42logo-128.png" alt="" class="size-7 shrink-0" />
      <span class="truncate">2S Exhibition</span>
    </template>

    <UNavigationMenu :items="links" aria-label="Pages" />

    <template #right>
      <!-- The name is personal data: it is rendered as text and never leaves the page. -->
      <div v-if="session.user" class="hidden items-center gap-1.5 lg:flex">
        <UAvatar :src="session.user.pictureUrl" :alt="session.user.name" size="xs" />
        <span class="max-w-40 truncate text-sm font-medium text-highlighted" data-test="signed-in-name">
          {{ session.user.name }}
        </span>
        <UButton
          :label="sessionTexts.signOut"
          icon="i-lucide-log-out"
          color="neutral"
          variant="ghost"
          size="sm"
          @click="session.signOut()"
        />
      </div>
      <UButton
        v-else-if="session.status === 'signedOut'"
        class="hidden lg:inline-flex"
        :to="accountStep"
        label="Sign in"
        icon="i-lucide-log-in"
        color="neutral"
        variant="ghost"
        size="sm"
      />
      <UColorModeButton />
    </template>

    <template #body>
      <UNavigationMenu :items="links" orientation="vertical" aria-label="Pages" class="-mx-2.5" />

      <div class="mt-4 border-t border-default pt-4">
        <div v-if="session.user" class="flex flex-wrap items-center justify-between gap-2">
          <div class="flex min-w-0 items-center gap-2">
            <UAvatar :src="session.user.pictureUrl" :alt="session.user.name" size="xs" />
            <span class="truncate text-sm font-medium text-highlighted">{{ session.user.name }}</span>
          </div>
          <UButton
            :label="sessionTexts.signOut"
            icon="i-lucide-log-out"
            color="neutral"
            variant="outline"
            size="sm"
            @click="session.signOut()"
          />
        </div>
        <UButton
          v-else-if="session.status === 'signedOut'"
          :to="accountStep"
          label="Sign in"
          icon="i-lucide-log-in"
          color="neutral"
          variant="outline"
          size="sm"
        />
      </div>
    </template>
  </UHeader>
</template>
