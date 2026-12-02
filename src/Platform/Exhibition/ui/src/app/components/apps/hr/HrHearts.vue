<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { heartRow, type Hearts } from './hr-logic'
import { hrTexts } from './hr-texts'

/**
 * The lives of an employee as a row of hearts: the whole ones filled, the lost ones cracked, hollow and gray. The
 * shape tells them apart, and the count stands beside the row in words, so color is never the only signal. The row
 * is decoration for a screen reader, which reads the count.
 *
 * The hearts are drawn here (the outlines of the lucide icons `heart` and `heart-crack`): an icon of the bundle is
 * a mask of its strokes and cannot be filled.
 */
const props = defineProps<{ hearts: Hearts }>()

const row = computed(() => heartRow(props.hearts))

// The heart that broke a moment ago wobbles once. Only a loss does that: when a scenario changes how many lives
// there are, the whole row changes at once and nothing moves.
const broke = ref<number>()
let timer: ReturnType<typeof setTimeout> | undefined

watch(
  () => ({ ...props.hearts }),
  (now, before) => {
    clearTimeout(timer)
    broke.value = now.lives === before.lives && now.left === before.left - 1 ? now.left : undefined
    if (broke.value !== undefined) {
      timer = setTimeout(() => {
        broke.value = undefined
      }, 700)
    }
  },
)

onBeforeUnmount(() => clearTimeout(timer))
</script>

<template>
  <div
    class="flex flex-wrap items-center gap-x-2.5 gap-y-1"
    data-test="hearts"
    :data-lives="hearts.lives"
    :data-left="hearts.left"
  >
    <span v-if="row.length > 0" class="flex flex-wrap gap-0.5" aria-hidden="true">
      <svg
        v-for="(heart, index) in row"
        :key="index"
        viewBox="0 0 24 24"
        class="size-5 shrink-0"
        :class="[heart === 'whole' ? 'text-error' : 'text-dimmed', index === broke ? 'hr-heart-broke' : undefined]"
        :fill="heart === 'whole' ? 'currentColor' : 'none'"
        stroke="currentColor"
        stroke-width="2"
        stroke-linecap="round"
        stroke-linejoin="round"
        focusable="false"
        :data-heart="heart"
      >
        <path
          v-if="heart === 'whole'"
          d="M2 9.5a5.5 5.5 0 0 1 9.591-3.676a.56.56 0 0 0 .818 0A5.49 5.49 0 0 1 22 9.5c0 2.29-1.5 4-3 5.5l-5.492 5.313a2 2 0 0 1-3 .019L5 15c-1.5-1.5-3-3.2-3-5.5"
        />
        <template v-else>
          <path
            d="M13.508 20.313a2 2 0 0 1-3 .019L5 15c-1.5-1.5-3-3.2-3-5.5a5.5 5.5 0 0 1 9.591-3.677a.6.6 0 0 0 .818.001A5.5 5.5 0 0 1 22 9.5c0 2.29-1.5 4-3 5.5z"
          />
          <path
            d="M12.409 5.824c-.702.792-1.15 1.496-1.415 2.166l2.153 2.156a.5.5 0 0 1 0 .707l-2.293 2.293a.5.5 0 0 0 0 .707L12 15"
          />
        </template>
      </svg>
    </span>
    <span class="text-xs font-medium text-toned" data-test="lives">
      {{ hrTexts.roster.lives(hearts.left, hearts.lives) }}
    </span>
  </div>
</template>

<style scoped>
/* Ends at once under reduced motion (main.css): the cracked heart is its still form. */
@keyframes hr-heart-break {
  0% {
    transform: scale(1.6) rotate(-14deg);
  }
  45% {
    transform: scale(0.85) rotate(9deg);
  }
  100% {
    transform: none;
  }
}

.hr-heart-broke {
  animation: hr-heart-break 0.6s ease-out 1;
}
</style>
