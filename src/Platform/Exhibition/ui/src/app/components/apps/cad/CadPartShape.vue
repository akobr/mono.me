<script setup lang="ts">
import type { PartDrawing } from './cad-texts'

/**
 * The drawing of a part, as a group for an `<svg>`: the scene of the ledge and the small pictures of the picker
 * both use it. The point (0, 0) is the middle of the part's bottom edge, so a part stands on whatever line it is
 * moved to. `cel` adds the flat light and shade of a cel-shaded cartoon, `outlines` the ink around every shape.
 *
 * The colors are the part's own in both themes; nothing here takes a color of a backend.
 */
defineProps<{
  drawing: PartDrawing
  /** What is painted on the part: the weight of an anvil. */
  mark?: string
  cel: boolean
  outlines: boolean
}>()
</script>

<template>
  <g class="cad-part" :class="{ 'cad-part-outlined': outlines }" :data-drawing="drawing">
    <template v-if="drawing === 'anvil'">
      <path
        class="iron ink"
        d="M-30 0 L30 0 L30 -8 L20 -10 Q12 -16 12 -24 L34 -28 L34 -44 L-18 -44 Q-34 -44 -46 -36 Q-30 -30 -12 -26 Q-12 -16 -20 -10 L-30 -8 Z"
      />
      <template v-if="cel">
        <path class="iron-light" d="M-18 -44 L34 -44 L34 -39 L-27 -39 Q-23 -43 -18 -44 Z" />
        <path class="iron-shade" d="M-30 0 L30 0 L30 -8 L20 -10 L-20 -10 L-30 -8 Z" />
        <path
          class="inked ink"
          d="M-30 0 L30 0 L30 -8 L20 -10 Q12 -16 12 -24 L34 -28 L34 -44 L-18 -44 Q-34 -44 -46 -36 Q-30 -30 -12 -26 Q-12 -16 -20 -10 L-30 -8 Z"
        />
      </template>
      <text v-if="mark" class="painted" x="11" y="-29.5" text-anchor="middle" font-size="8.5" font-weight="700">
        {{ mark }}
      </text>
    </template>

    <template v-else-if="drawing === 'piano'">
      <rect class="piano-leg ink" x="-39" y="-24" width="5" height="24" rx="1" />
      <rect class="piano-leg ink" x="31" y="-24" width="5" height="24" rx="1" />
      <rect class="piano-leg ink" x="-5" y="-24" width="4" height="18" />
      <rect class="piano-leg ink" x="-10" y="-8" width="14" height="3.5" rx="1" />
      <path class="piano ink" d="M-45 -22 L-45 -41 Q-45 -47 -39 -47 L29 -47 Q46 -47 46 -34.5 Q46 -22 33 -22 Z" />
      <path v-if="cel" class="piano-light" d="M-39 -47 L29 -47 Q39 -47 43.5 -41.5 L-45 -41.5 Q-45 -47 -39 -47 Z" />
      <rect class="keys ink" x="-45" y="-33" width="31" height="6.5" />
      <path class="key-gaps" d="M-39 -33 v4 M-33 -33 v4 M-27 -33 v4 M-21 -33 v4" />
      <path
        v-if="cel"
        class="inked ink"
        d="M-45 -22 L-45 -41 Q-45 -47 -39 -47 L29 -47 Q46 -47 46 -34.5 Q46 -22 33 -22 Z"
      />
    </template>

    <template v-else-if="drawing === 'safe'">
      <rect class="steel-dark ink" x="-24" y="-5" width="10" height="5" />
      <rect class="steel-dark ink" x="14" y="-5" width="10" height="5" />
      <rect class="safe ink" x="-28" y="-56" width="56" height="52" rx="5" />
      <path v-if="cel" class="safe-shade" d="M19 -56 L23 -56 Q28 -56 28 -51 L28 -9 Q28 -4 23 -4 L19 -4 Z" />
      <rect class="safe-door ink" x="-21" y="-49" width="37" height="38" rx="3" />
      <circle class="safe-dial ink" cx="-6" cy="-30" r="8.5" />
      <path class="dial-marks" d="M-6 -38.5 v3 M-6 -24.5 v3 M-14.5 -30 h3 M-0.5 -30 h3" />
      <circle class="steel-dark" cx="-6" cy="-30" r="2.5" />
      <rect class="safe-dial ink" x="7.5" y="-37" width="4" height="14" rx="2" />
      <rect v-if="cel" class="inked ink" x="-28" y="-56" width="56" height="52" rx="5" />
    </template>

    <template v-else-if="drawing === 'boulder'">
      <path class="rock ink" d="M-16 0 Q-20 -9 -11 -15 Q-1 -21 10 -15 Q20 -9 16 0 Z" />
      <template v-if="cel">
        <path class="rock-light" d="M-12 -9 Q-9 -15 -1 -16.5 Q-7 -12 -8 -7 Z" />
        <path class="rock-shade" d="M16 0 Q19.5 -8 12 -13.5 Q13 -6 6 0 Z" />
        <path class="inked ink" d="M-16 0 Q-20 -9 -11 -15 Q-1 -21 10 -15 Q20 -9 16 0 Z" />
      </template>
      <path class="crack" d="M1 -17 l-3 6 l4 3" />
    </template>

    <template v-else>
      <rect class="crate ink" x="-24" y="-44" width="48" height="44" rx="2" />
      <path v-if="cel" class="crate-shade" d="M17 -44 L22 -44 Q24 -44 24 -42 L24 -2 Q24 0 22 0 L17 0 Z" />
      <path class="planks" d="M-24 -33 h48 M-24 -11 h48 M-17 -33 L17 -11 M17 -33 L-17 -11" />
      <rect v-if="cel" class="inked ink" x="-24" y="-44" width="48" height="44" rx="2" />
    </template>
  </g>
</template>

<style scoped>
.cad-part {
  --cad-ink: #2b1d14;
  --cad-iron: #4b5563;
  --cad-iron-light: #8792a0;
  --cad-iron-shade: #374151;
  --cad-painted: #f5f1e6;
  --cad-piano: #26292e;
  --cad-piano-light: #5b6370;
  --cad-keys: #fbfaf5;
  --cad-safe: #5a6b7a;
  --cad-safe-shade: #44535f;
  --cad-safe-door: #7d8e9c;
  --cad-safe-dial: #dfe5ea;
  --cad-steel-dark: #2f3a44;
  --cad-rock: #9c8a75;
  --cad-rock-light: #c2b29d;
  --cad-rock-shade: #7b6a58;
  --cad-crate: #c08a4a;
  --cad-crate-shade: #99682f;
}

/* At night the parts are lighter, so they stand out against the sky as they do by day. */
.dark .cad-part {
  --cad-ink: #0d0f18;
  --cad-iron: #9aa5b1;
  --cad-iron-light: #c8d0d9;
  --cad-iron-shade: #6f7b89;
  --cad-painted: #0d0f18;
  --cad-piano: #b98b5e;
  --cad-piano-light: #d9b48d;
  --cad-keys: #fbfaf5;
  --cad-safe: #8fa1b3;
  --cad-safe-shade: #6c7e90;
  --cad-safe-door: #b4c2cf;
  --cad-safe-dial: #eef2f5;
  --cad-steel-dark: #2a333d;
  --cad-rock: #b8a892;
  --cad-rock-light: #d8cab7;
  --cad-rock-shade: #8d7d69;
  --cad-crate: #c99a5b;
  --cad-crate-shade: #a2743a;
}

.ink {
  stroke: none;
}

.cad-part-outlined .ink {
  stroke: var(--cad-ink);
  stroke-width: 2.5;
  stroke-linejoin: round;
}

/* The ink once more over the light and the shade, which would otherwise cover half of it. */
.inked {
  fill: none;
}

.iron {
  fill: var(--cad-iron);
}

.iron-light {
  fill: var(--cad-iron-light);
}

.iron-shade {
  fill: var(--cad-iron-shade);
}

.painted {
  fill: var(--cad-painted);
  font-family: var(--font-sans);
}

.piano {
  fill: var(--cad-piano);
}

.piano-leg {
  fill: var(--cad-piano);
}

.piano-light {
  fill: var(--cad-piano-light);
}

.keys {
  fill: var(--cad-keys);
}

.key-gaps,
.dial-marks,
.crack,
.planks {
  fill: none;
  stroke: var(--cad-ink);
  stroke-width: 1.5;
  stroke-linecap: round;
  stroke-linejoin: round;
}

.safe {
  fill: var(--cad-safe);
}

.safe-shade {
  fill: var(--cad-safe-shade);
}

.safe-door {
  fill: var(--cad-safe-door);
}

.safe-dial {
  fill: var(--cad-safe-dial);
}

.steel-dark {
  fill: var(--cad-steel-dark);
}

.rock {
  fill: var(--cad-rock);
}

.rock-light {
  fill: var(--cad-rock-light);
}

.rock-shade {
  fill: var(--cad-rock-shade);
}

.crate {
  fill: var(--cad-crate);
}

.crate-shade {
  fill: var(--cad-crate-shade);
}
</style>
