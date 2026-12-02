<script setup lang="ts">
import { computed } from 'vue'
import { stickerOf } from './social-logic'

/**
 * A favorite GIF of the workspace as a drawn sticker. The drawings are part of the page: the content security
 * policy lets no image in from elsewhere, and a GIF of the platform is only a name. A name without a drawing gets
 * the plain sticker. The drawing is decoration; the name stands beside it as text.
 *
 * `frozen` puts it on ice (the quota is zero), `lively` lets it pop and wiggle for a moment (it was just posted).
 * Both movements are CSS animations, so they stand still under prefers-reduced-motion.
 */
const props = withDefaults(defineProps<{ gif: string; frozen?: boolean; lively?: boolean }>(), {
  frozen: false,
  lively: false,
})

const sticker = computed(() => stickerOf(props.gif))
</script>

<template>
  <svg
    viewBox="0 0 96 96"
    class="sticker"
    :class="{ 'sticker-lively': lively }"
    aria-hidden="true"
    focusable="false"
    :data-sticker="sticker"
    :data-frozen="frozen ? 'true' : undefined"
  >
    <g :class="frozen ? 'opacity-80 grayscale' : undefined">
      <!-- A thumbs up, with a cartoon cuff. -->
      <template v-if="sticker === 'thumbs-up'">
        <circle cx="48" cy="48" r="46" fill="#DBEAFE" />
        <g stroke="#18181B" stroke-width="3" stroke-linejoin="round" stroke-linecap="round">
          <rect x="16" y="46" width="15" height="33" rx="3" fill="#FFFFFF" />
          <path
            d="M31 50 C40 44 44 36 44 26 C44 18 54 17 55 27 C55.5 33 54 38 52 43 L68 43 C76 43 77 53 71 54 C76 56 75 64 69 65 C73 67 71 74 66 75 C68 79 65 82 60 82 L44 82 C39 82 35 80 31 78 Z"
            fill="#FBBF24"
          />
          <path d="M71 54 H59 M69 65 H58 M66 75 H57" fill="none" />
        </g>
        <path
          d="M66 22 l5 -7 M75 31 l8 -3 M58 14 l1 -8"
          fill="none"
          stroke="#2563EB"
          stroke-width="3"
          stroke-linecap="round"
        />
      </template>

      <!-- A volcano that gets a high five: a hand of lava from the crater, a hand from above, a spark between. -->
      <template v-else-if="sticker === 'volcano-high-five'">
        <circle cx="48" cy="48" r="46" fill="#FFE4E6" />
        <g stroke="#18181B" stroke-width="3" stroke-linejoin="round" stroke-linecap="round">
          <path d="M39 52 L33 38 L42 35 L47 52 Z" fill="#F97316" />
          <path d="M8 86 L33 50 H63 L88 86 Z" fill="#A8A29E" />
          <path d="M33 50 H63 L59 58 Q56 62 53 57 Q50 66 46 58 Q43 63 39 57 Z" fill="#F97316" />
          <path d="M43 77 Q48 81 53 77" fill="none" />
          <g transform="translate(35 27) rotate(24)">
            <path d="M-7 11 V-5 Q-7 -13 0 -13 Q7 -13 7 -5 V11 Z" fill="#FB923C" />
            <path d="M-7 3 Q-14 0 -13 7 Q-12 11 -7 9" fill="#FB923C" />
          </g>
          <path d="M74 4 L62 20 L69 25 L84 10 Z" fill="#FDE68A" />
          <g transform="translate(60 27) rotate(-24)">
            <path d="M-7 11 V-5 Q-7 -13 0 -13 Q7 -13 7 -5 V11 Z" fill="#FBBF24" />
            <path d="M7 3 Q14 0 13 7 Q12 11 7 9" fill="#FBBF24" />
          </g>
        </g>
        <circle cx="42" cy="71" r="2" fill="#18181B" />
        <circle cx="54" cy="71" r="2" fill="#18181B" />
        <path
          d="M48 9 v-6 M40 11 l-4 -5 M56 11 l4 -5"
          fill="none"
          stroke="#DC2626"
          stroke-width="3"
          stroke-linecap="round"
        />
      </template>

      <!-- An evil laugh, but friendly: horns and slanted brows over eyes that are shut with joy. -->
      <template v-else-if="sticker === 'evil-laugh-but-friendly'">
        <circle cx="48" cy="48" r="46" fill="#EDE9FE" />
        <g stroke="#18181B" stroke-width="3" stroke-linejoin="round" stroke-linecap="round">
          <path d="M28 36 L21 16 L39 27 Z" fill="#EF4444" />
          <path d="M68 36 L75 16 L57 27 Z" fill="#EF4444" />
          <circle cx="48" cy="53" r="28" fill="#FDE047" />
          <path d="M31 41 L43 46 M65 41 L53 46" fill="none" stroke-width="4" />
          <path d="M33 52 Q38 47 43 52 M53 52 Q58 47 63 52" fill="none" />
          <path d="M33 59 H63 Q62 77 48 77 Q34 77 33 59 Z" fill="#7F1D1D" />
          <path d="M37 60 H59 V64 H37 Z" fill="#FFFFFF" stroke-width="2" />
        </g>
        <path d="M42 74 Q48 69 54 74 Q48 77 42 74 Z" fill="#F87171" />
        <path
          d="M9 30 l-5 -4 M12 23 l-3 -6 M87 30 l5 -4 M84 23 l3 -6"
          fill="none"
          stroke="#7C3AED"
          stroke-width="3"
          stroke-linecap="round"
        />
      </template>

      <!-- A favorite this page has no drawing for: a frame that says what it is. -->
      <template v-else>
        <circle cx="48" cy="48" r="46" fill="#E4E4E7" />
        <g stroke="#18181B" stroke-width="3" stroke-linejoin="round" stroke-linecap="round">
          <rect x="18" y="28" width="60" height="40" rx="7" fill="#FFFFFF" />
          <path d="M36 41 H31 Q27 41 27 45 V51 Q27 55 31 55 H36 V49 H33" fill="none" />
          <path d="M45 41 V55" fill="none" />
          <path d="M54 55 V41 H64 M54 48 H61" fill="none" />
        </g>
        <path
          d="M74 20 l4 -6 M80 27 l7 -2 M16 78 l-5 5"
          fill="none"
          stroke="#52525B"
          stroke-width="3"
          stroke-linecap="round"
        />
      </template>
    </g>

    <!-- On ice: the quota is zero. A pale sheet over the drawing and a few flakes. -->
    <g v-if="frozen">
      <circle cx="48" cy="48" r="46" fill="#BAE6FD" opacity="0.45" />
      <path
        d="M20 22 v10 M15 27 h10 M16.5 23.5 l7 7 M23.5 23.5 l-7 7 M76 66 v10 M71 71 h10 M72.5 67.5 l7 7 M79.5 67.5 l-7 7"
        fill="none"
        stroke="#0369A1"
        stroke-width="2"
        stroke-linecap="round"
      />
    </g>
  </svg>
</template>

<style scoped>
/* A posted sticker pops in and wiggles three times, then stands still: under five seconds, so it needs no pause
   button, and under prefers-reduced-motion main.css ends both at once, which leaves the drawing as it is. */
@keyframes sticker-pop {
  from {
    transform: scale(0.6);
  }
  60% {
    transform: scale(1.12);
  }
}

@keyframes sticker-wiggle {
  25% {
    transform: rotate(-7deg);
  }
  75% {
    transform: rotate(7deg);
  }
}

.sticker {
  display: block;
  transform-origin: 50% 60%;
}

.sticker-lively {
  animation:
    sticker-pop 0.45s ease-out 1,
    sticker-wiggle 0.6s ease-in-out 0.45s 3;
}
</style>
