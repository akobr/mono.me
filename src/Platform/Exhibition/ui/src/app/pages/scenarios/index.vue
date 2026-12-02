<script setup lang="ts">
// The catalog of scenarios and what is on stage now. Open to everyone; only Start asks for an account.
</script>

<template>
  <div class="space-y-6">
    <div class="space-y-2">
      <h1 class="text-2xl font-semibold text-highlighted">The scenarios</h1>
      <p class="max-w-3xl text-muted">
        A scenario changes one thing on the stage, holds it for a while and puts it back. The stage is shared: what one
        visitor starts, everyone sees.
      </p>
    </div>

    <ScenarioCatalog />
  </div>
</template>
