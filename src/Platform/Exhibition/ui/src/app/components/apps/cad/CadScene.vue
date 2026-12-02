<script setup lang="ts">
import { computed } from 'vue'
import { ledgeScene, type LedgeFrame } from './cad-simulation'
import { drawingHeights, type LedgeLook, type PartInfo } from './cad-texts'

/**
 * The ledge as a picture: a mesa with a ledge, the canyon floor, the worker (a small crane with an eye) and one
 * part, drawn at one moment of a drop. The picture has no clock of its own: whoever shows it hands in the frame,
 * so the same component is the animation, its last frame and the three still pictures of reduced motion.
 *
 * `look` is the tenant's `rendering`: the flat light and shade of a cel-shaded cartoon, the ink of the outlines,
 * and the speed lines of a fall are each drawn only when the configuration says so. To a screen reader the picture
 * is one image with the label that is handed in; what happens is said as text around it.
 */
const props = defineProps<{
  frame: LedgeFrame
  /** The part on the ledge or in the air; none for an empty catalog. */
  part?: PartInfo
  /** The next part, which waits on the ledge once the one before left it. */
  waiting?: PartInfo
  look: LedgeLook
  /** The accessible name of the picture. */
  label: string
  /** The countdown beside a hanging part: how much is left (1 to 0), and the time as text. */
  countdown?: { fraction: number; text: string }
}>()

const { width, height, floorY, airX, restX, ledgeY } = ledgeScene

/** Where the worker's pulley hangs, and how far its empty claw is let down. */
const pulleyY = 58
const idleClawY = 88

const partHeight = computed(() => (props.part ? drawingHeights[props.part.drawing] * props.part.scale : 0))

const partTransform = computed(() => {
  const { x, y, rotation, squash } = props.frame
  const scale = props.part?.scale ?? 1
  // A landing presses the part flat for a moment: wider and lower, about its bottom edge.
  return `translate(${x} ${y}) rotate(${rotation}) scale(${scale * (1 + 0.14 * squash)} ${scale * (1 - 0.22 * squash)})`
})

/** The claw is on the top of a part that the worker holds, and up at the jib otherwise. */
const clawY = computed(() => (props.frame.held ? props.frame.y - partHeight.value - 7 : idleClawY))

/** The speed lines above a falling part: longer and stronger as it gets faster. */
const speedLines = computed(() => {
  const { speed, x, y } = props.frame
  if (!props.look.speedLines || speed <= 0 || !props.part) {
    return []
  }

  const top = y - partHeight.value - 8
  const half = 30 * props.part.scale
  return [-1, -0.36, 0.36, 1].map((side, index) => ({
    x: x + side * half,
    from: top,
    to: top - (22 + 58 * speed) * (index % 2 === 0 ? 0.7 : 1),
  }))
})

/** The shadow on the canyon floor under a part that comes down. */
const shadow = computed(() => {
  const { phase, progress } = props.frame
  if (!props.look.cel || !props.part || (phase !== 'fall' && phase !== 'landed')) {
    return undefined
  }
  const grown = phase === 'landed' ? 1 : progress
  return { rx: (14 + 26 * grown) * props.part.scale, opacity: 0.12 + 0.2 * grown }
})

/** The dust of a landing: five clouds that spread and fade. */
const puff = computed(() => {
  const amount = props.frame.puff
  if (amount === undefined) {
    return []
  }
  return [-2, -1, 0, 1, 2].map((side) => ({
    cx: props.frame.x + side * (16 + 22 * amount),
    cy: floorY - 5 - 12 * amount * (1 - Math.abs(side) / 3),
    r: 7 + 11 * amount - Math.abs(side),
    opacity: 1 - amount,
  }))
})

/** The ring of the countdown, as the dashes of a circle that starts at the top. */
const ringRadius = 24
const ringLength = 2 * Math.PI * ringRadius
const ringDashes = computed(() =>
  props.countdown ? `${ringLength * Math.min(1, Math.max(0, props.countdown.fraction))} ${ringLength}` : undefined,
)
</script>

<template>
  <svg
    :viewBox="`0 0 ${width} ${height}`"
    class="cad-scene block h-auto w-full"
    :class="{ 'cad-scene-outlined': look.outlines }"
    role="img"
    :aria-label="label"
    focusable="false"
    data-test="cad-scene"
    :data-phase="frame.phase"
    :data-worker="frame.worker"
    :data-cel="look.cel"
    :data-outlines="look.outlines"
    :data-speed-lines="look.speedLines"
  >
    <!-- The sky, the sun (the moon at night) and two clouds -->
    <rect class="sky" :width="width" :height="height" />
    <template v-if="look.cel">
      <rect class="sky-low" y="262" :width="width" height="120" />
      <g class="stars">
        <circle cx="20" cy="112" r="1.6" />
        <circle cx="92" cy="74" r="1.3" />
        <circle cx="306" cy="22" r="1.6" />
        <circle cx="430" cy="64" r="1.3" />
        <circle cx="520" cy="28" r="1.8" />
        <circle cx="612" cy="44" r="1.3" />
        <circle cx="500" cy="170" r="1.3" />
      </g>
      <circle class="sun-halo" cx="585" cy="108" r="37" />
    </template>
    <circle class="sun ink" cx="585" cy="108" r="26" />
    <path class="cloud ink" d="M30 46 Q26 36 38 34 Q40 22 54 24 Q62 12 78 20 Q92 18 92 32 Q102 34 98 46 Z" />
    <path v-if="look.cel" class="cloud-shade" d="M30.5 46 Q29 41 33 40 L96.5 40 Q99.5 42.5 98 46 Z" />
    <g transform="translate(478 196) scale(0.72)">
      <path class="cloud ink" d="M30 46 Q26 36 38 34 Q40 22 54 24 Q62 12 78 20 Q92 18 92 32 Q102 34 98 46 Z" />
      <path v-if="look.cel" class="cloud-shade" d="M30.5 46 Q29 41 33 40 L96.5 40 Q99.5 42.5 98 46 Z" />
    </g>

    <!-- Far buttes, the canyon floor and a cactus -->
    <path class="butte ink" d="M470 378 L483 304 L541 304 L553 378 Z" />
    <path class="butte ink" d="M566 378 L576 334 L622 334 L632 378 Z" />
    <template v-if="look.cel">
      <path class="butte-shade" d="M522 304 L541 304 L553 378 L533 378 Z" />
      <path class="butte-shade" d="M607 334 L622 334 L632 378 L616 378 Z" />
    </template>
    <rect class="floor" y="378" :width="width" height="42" />
    <path v-if="look.cel" class="floor-shade" d="M0 405 L640 397 L640 420 L0 420 Z" />
    <path class="line" :d="`M0 ${floorY} H${width}`" />
    <!-- At the foot of the first butte: clear of the place where the biggest anvil lands. -->
    <g transform="translate(54 0)">
      <path
        class="cactus ink"
        d="M436 368 L426 368 Q422 368 422 364 L422 354 Q422 351 425 351 Q428 351 428 354 L428 362 L436 362 Z"
      />
      <path
        class="cactus ink"
        d="M444 362 L452 362 L452 351 Q452 348 455 348 Q458 348 458 351 L458 364 Q458 368 454 368 L444 368 Z"
      />
      <path class="cactus ink" d="M434 378 L434 350 Q434 344 440 344 Q446 344 446 350 L446 378 Z" />
      <path v-if="look.cel" class="cactus-shade" d="M442 345 Q446 346 446 350 L446 378 L442 378 Z" />
    </g>

    <ellipse
      v-if="shadow"
      class="ground-shadow"
      :cx="airX"
      :cy="floorY + 9"
      :rx="shadow.rx"
      ry="5"
      :opacity="shadow.opacity"
    />

    <!-- The mesa with its ledge -->
    <path class="mesa ink" d="M-4 150 L300 150 L297 163 L252 181 L264 378 L-4 378 Z" />
    <template v-if="look.cel">
      <path class="mesa-light" d="M-4 150 L300 150 L298.4 157 L-4 157 Z" />
      <path class="mesa-shade" d="M206 181 L252 181 L264 378 L226 378 Z" />
      <path class="mesa-shade" d="M240 163 L297 163 L252 181 L236 181 Z" />
      <path class="strata" d="M-4 222 H124 M150 222 H206 M-4 296 H78 M104 296 H212" />
      <path class="mesa-outline ink" d="M-4 150 L300 150 L297 163 L252 181 L264 378 L-4 378 Z" />
    </template>

    <!-- The worker: a crane that watches the ledge, with its cable and claw over the air beside it -->
    <g class="worker" :data-mood="frame.worker">
      <rect class="steel-dark ink" x="116" y="38" width="30" height="24" rx="3" />
      <path class="brace" d="M174 102 L234 55" />
      <rect class="steel ink" x="164" y="54" width="12" height="64" />
      <rect v-if="look.cel" class="steel-shade" x="172" y="55" width="3" height="62" />
      <rect class="steel ink" x="128" y="45" width="262" height="10" rx="2" />
      <rect v-if="look.cel" class="steel-light" x="130" y="46.5" width="258" height="2.5" />
      <rect class="hazard ink" x="380" y="43" width="14" height="14" rx="2" />
      <rect class="steel-dark ink" x="146" y="142" width="48" height="8" rx="4" />
      <rect class="steel ink" x="150" y="116" width="40" height="28" rx="5" />
      <path v-if="look.cel" class="steel-shade" d="M183 116 h2 q5 0 5 5 v18 q0 5 -5 5 h-2 Z" />
      <rect
        class="lamp ink"
        :class="{ 'lamp-on': frame.worker === 'holding' }"
        x="155"
        y="109"
        width="8"
        height="7"
        rx="2"
      />
      <path v-if="frame.worker === 'holding'" class="rays" d="M159 105 v-5 M152 107 l-4 -4 M166 107 l4 -4" />
      <template v-if="frame.worker === 'ignoring'">
        <circle class="eyelid ink" cx="174" cy="130" r="7.5" />
        <path class="lash" d="M168 130 Q174 134.5 180 130" />
      </template>
      <template v-else>
        <circle class="eye ink" cx="174" cy="130" r="7.5" />
        <circle
          class="pupil"
          :cx="frame.worker === 'waiting' ? 175 : 177"
          :cy="frame.worker === 'released' ? 132.5 : frame.worker === 'holding' ? 129 : 130"
          r="3.2"
        />
      </template>

      <line class="cable" :x1="airX" :y1="pulleyY + 6" :x2="airX" :y2="clawY" />
      <circle class="hazard ink" :cx="airX" :cy="pulleyY" r="8" />
      <circle class="steel-dark" :cx="airX" :cy="pulleyY" r="2.6" />
      <g :transform="`translate(${airX} ${clawY})`" :data-claw="frame.held ? 'closed' : 'open'">
        <path v-if="frame.held" class="claw" d="M-8 0 Q-13 8 -4 10.5 M8 0 Q13 8 4 10.5" />
        <path v-else class="claw" d="M-7 0 Q-17 4 -13 12 M7 0 Q17 4 13 12" />
        <circle class="claw-hub" r="3.8" />
      </g>
    </g>

    <!-- The part, with what a fall and a landing add -->
    <g
      v-if="speedLines.length > 0"
      class="speed-lines"
      :opacity="Math.min(1, frame.speed * 1.3)"
      data-test="speed-lines"
    >
      <line v-for="line in speedLines" :key="line.x" :x1="line.x" :y1="line.from" :x2="line.x" :y2="line.to" />
    </g>
    <g v-if="waiting" :transform="`translate(${restX} ${ledgeY}) scale(${waiting.scale})`" data-test="scene-waiting">
      <CadPartShape :drawing="waiting.drawing" :mark="waiting.mark" :cel="look.cel" :outlines="look.outlines" />
    </g>
    <g v-if="part" :transform="partTransform" :opacity="frame.opacity" data-test="scene-part">
      <CadPartShape :drawing="part.drawing" :mark="part.mark" :cel="look.cel" :outlines="look.outlines" />
    </g>
    <path
      v-if="frame.landed && part"
      class="cracks"
      :d="`M${frame.x - 40 * part.scale} ${floorY + 2} l-13 6 M${frame.x + 40 * part.scale} ${floorY + 2} l13 6 M${frame.x - 12} ${floorY + 5} l-5 9 M${frame.x + 14} ${floorY + 5} l6 8`"
    />
    <g v-if="puff.length > 0" data-test="puff">
      <circle
        v-for="cloud in puff"
        :key="cloud.cx"
        class="dust ink"
        :cx="cloud.cx"
        :cy="cloud.cy"
        :r="cloud.r"
        :opacity="cloud.opacity"
      />
    </g>

    <!-- The countdown of a hang: a ring that runs out, with the time in it -->
    <g v-if="countdown" transform="translate(470 112)" data-test="scene-countdown">
      <circle class="bubble" r="31" />
      <circle class="count-track" :r="ringRadius" />
      <circle class="count-ring" :r="ringRadius" :stroke-dasharray="ringDashes" transform="rotate(-90)" />
      <text class="bubble-text" y="5.5" text-anchor="middle" font-size="15" font-weight="700">
        {{ countdown.text }}
      </text>
    </g>
  </svg>
</template>

<style scoped>
/* The palette of the picture: a desert by day in the light theme, by night in the dark one. Fixed colors of this
   page; the brand color of a Company is never used here. */
.cad-scene {
  --cad-ink: #2b1d14;
  --cad-sky: #c4e8f6;
  --cad-sky-low: #e2f4fa;
  --cad-sun: #ffd35c;
  --cad-sun-halo: #ffeaa8;
  --cad-cloud: #ffffff;
  --cad-cloud-shade: #d9e9f1;
  --cad-butte: #e8b48c;
  --cad-butte-shade: #d49a72;
  --cad-mesa: #dc7c42;
  --cad-mesa-light: #f2a96e;
  --cad-mesa-shade: #b9602f;
  --cad-floor: #edcf9c;
  --cad-floor-shade: #dbb47c;
  --cad-cactus: #5fa055;
  --cad-cactus-shade: #447f41;
  --cad-steel: #6f8291;
  --cad-steel-light: #9fb0bd;
  --cad-steel-shade: #536473;
  --cad-steel-dark: #2f3a44;
  --cad-cable: #2f3a44;
  --cad-hazard: #f4c430;
  --cad-eye: #ffffff;
  --cad-dust: #f6ead0;
  --cad-speed: #2b1d14;
  --cad-bubble: #fffaf0;
  --cad-bubble-track: #e3d9c6;
}

.dark .cad-scene {
  --cad-ink: #0d0f18;
  --cad-sky: #1b2444;
  --cad-sky-low: #2a3560;
  --cad-sun: #f3ecd0;
  --cad-sun-halo: #323e6c;
  --cad-cloud: #46527f;
  --cad-cloud-shade: #37426b;
  --cad-butte: #5d4a63;
  --cad-butte-shade: #4a3a52;
  --cad-mesa: #8a4d33;
  --cad-mesa-light: #a8684a;
  --cad-mesa-shade: #693825;
  --cad-floor: #5a4638;
  --cad-floor-shade: #47362b;
  --cad-cactus: #3f7048;
  --cad-cactus-shade: #2f5638;
  --cad-steel: #8194a5;
  --cad-steel-light: #aebccb;
  --cad-steel-shade: #627384;
  --cad-steel-dark: #465261;
  --cad-cable: #c8d0d9;
  --cad-hazard: #e9b92b;
  --cad-eye: #f5f1e6;
  --cad-dust: #cfc3a8;
  --cad-speed: #e8ecf5;
  --cad-bubble: #fffaf0;
  --cad-bubble-track: #e3d9c6;
}

.ink {
  stroke: none;
}

.cad-scene-outlined .ink {
  stroke: var(--cad-ink);
  stroke-width: 3;
  stroke-linejoin: round;
}

.sky {
  fill: var(--cad-sky);
}

.sky-low {
  fill: var(--cad-sky-low);
}

/* The stars come out with the dark theme. */
.stars {
  display: none;
  fill: var(--cad-sun);
}

.dark .stars {
  display: inline;
}

.sun {
  fill: var(--cad-sun);
}

.sun-halo {
  fill: var(--cad-sun-halo);
}

.cloud {
  fill: var(--cad-cloud);
}

.cloud-shade {
  fill: var(--cad-cloud-shade);
}

.butte {
  fill: var(--cad-butte);
}

.butte-shade {
  fill: var(--cad-butte-shade);
}

.floor {
  fill: var(--cad-floor);
}

.floor-shade {
  fill: var(--cad-floor-shade);
}

/* The edge of the canyon floor is a line of ink, so it comes and goes with the outlines. */
.line {
  fill: none;
  stroke: none;
}

.cad-scene-outlined .line {
  stroke: var(--cad-ink);
  stroke-width: 3;
}

.cactus {
  fill: var(--cad-cactus);
}

.cactus-shade {
  fill: var(--cad-cactus-shade);
}

.ground-shadow {
  fill: var(--cad-ink);
}

.mesa {
  fill: var(--cad-mesa);
}

.mesa-light {
  fill: var(--cad-mesa-light);
}

.mesa-shade {
  fill: var(--cad-mesa-shade);
}

.mesa-outline {
  fill: none;
}

.strata {
  fill: none;
  stroke: var(--cad-mesa-shade);
  stroke-width: 3;
  stroke-linecap: round;
}

.steel {
  fill: var(--cad-steel);
}

.steel-light {
  fill: var(--cad-steel-light);
}

.steel-shade {
  fill: var(--cad-steel-shade);
}

.steel-dark {
  fill: var(--cad-steel-dark);
}

.brace {
  fill: none;
  stroke: var(--cad-steel-shade);
  stroke-width: 5;
  stroke-linecap: round;
}

.hazard {
  fill: var(--cad-hazard);
}

.lamp {
  fill: var(--cad-steel-dark);
}

.lamp-on {
  fill: var(--cad-hazard);
}

.rays {
  fill: none;
  stroke: var(--cad-hazard);
  stroke-width: 2.4;
  stroke-linecap: round;
}

.eye {
  fill: var(--cad-eye);
}

.eyelid {
  fill: var(--cad-steel-shade);
}

.lash {
  fill: none;
  stroke: var(--cad-steel-dark);
  stroke-width: 2.4;
  stroke-linecap: round;
}

.pupil {
  fill: var(--cad-steel-dark);
}

.cable {
  stroke: var(--cad-cable);
  stroke-width: 2.4;
}

.claw {
  fill: none;
  stroke: var(--cad-cable);
  stroke-width: 3.2;
  stroke-linecap: round;
}

.claw-hub {
  fill: var(--cad-cable);
}

.speed-lines {
  stroke: var(--cad-speed);
  stroke-width: 3.2;
  stroke-linecap: round;
}

.cracks {
  fill: none;
  stroke: var(--cad-floor-shade);
  stroke-width: 2.6;
  stroke-linecap: round;
}

.cad-scene-outlined .cracks {
  stroke: var(--cad-ink);
}

.dust {
  fill: var(--cad-dust);
}

.bubble {
  fill: var(--cad-bubble);
  stroke: #2b1d14;
  stroke-width: 2.5;
}

.count-track {
  fill: none;
  stroke: var(--cad-bubble-track);
  stroke-width: 5;
}

.count-ring {
  fill: none;
  stroke: #2b1d14;
  stroke-width: 5;
}

.bubble-text {
  fill: #2b1d14;
  font-family: var(--font-sans);
  font-variant-numeric: tabular-nums;
}
</style>
