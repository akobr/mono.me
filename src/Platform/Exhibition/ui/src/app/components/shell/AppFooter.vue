<script setup lang="ts">
// The small print of every page: nobody should take Acme Corp for a customer.
const documentation = 'https://42for.net/platform/introduction'
</script>

<template>
  <footer class="border-t border-default">
    <UContainer class="flex flex-wrap items-center justify-between gap-x-6 gap-y-2 py-4 text-sm text-muted">
      <p>Fourth Wall Software, Acme Corp and Globex are fictional. The platform under them is not.</p>
      <a :href="documentation" target="_blank" rel="noopener" class="text-primary underline">
        2S Platform documentation
      </a>
    </UContainer>
  </footer>
</template>
