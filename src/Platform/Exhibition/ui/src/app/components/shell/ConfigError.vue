<script setup lang="ts">
// Shown in place of every page when /app-config.json lacks a required address: the exhibition is all backends, so
// without them there is nothing to show. The message names the members, for whoever deployed it.
defineProps<{ message: string }>()
</script>

<template>
  <main class="flex min-h-dvh flex-col items-center justify-center bg-muted px-4 py-10">
    <div class="mb-6 flex items-center gap-2 text-lg font-semibold">
      <img src="@/assets/images/42logo-128.png" alt="" class="size-7" />
      <span>2S Exhibition</span>
    </div>
    <UCard class="w-full max-w-xl">
      <div class="space-y-3" role="alert">
        <h1 class="flex items-center gap-2 text-lg font-semibold text-highlighted">
          <UIcon name="i-lucide-construction" class="size-5 shrink-0 text-warning" />
          The exhibition is not set up
        </h1>
        <p class="text-sm">It does not know where its backends are. That is a problem of the deployment, not yours.</p>
        <p class="rounded-md bg-elevated p-3 font-mono text-xs break-words text-toned" data-test="config-error">
          {{ message }}
        </p>
      </div>
    </UCard>
  </main>
</template>
