<script setup lang="ts">
import { computed } from 'vue'
import { formatCountdown, formatDuration, stillFrames, type LedgePlan } from './cad-simulation'
import { cadTexts, type LedgeLook, type PartInfo } from './cad-texts'

/**
 * A drop as three still pictures, for a visitor who asked the system for less motion: the worker holds the part,
 * lets go, and the part falls or drifts. A part that nobody held goes off the ledge, is not noticed, and falls or
 * drifts. The numbers that the animation would play stand in the captions.
 */
const props = defineProps<{ plan: LedgePlan; part: PartInfo; look: LedgeLook }>()

const texts = cadTexts.stills

const pictures = computed(() => {
  const { result, hang, fall } = props.plan
  const frames = stillFrames(props.plan)
  const ending = fall
    ? texts.falls(result.fallMs === undefined ? undefined : formatDuration(fall.realMs))
    : texts.drifts

  const captions = hang
    ? [texts.holds(formatDuration(hang.realMs)), texts.letsGo, ending]
    : [texts.offTheLedge, texts.noNotice, ending]

  return frames.map((frame, index) => ({
    frame,
    caption: captions[index]!,
    // The first picture of a held part shows the whole hang on the worker's clock.
    countdown: index === 0 && hang ? { fraction: 1, text: formatCountdown(hang.realMs) } : undefined,
  }))
})
</script>

<template>
  <ol class="grid gap-3 sm:grid-cols-3" :aria-label="texts.label" data-test="cad-stills">
    <li v-for="(picture, index) in pictures" :key="index" class="min-w-0">
      <figure>
        <div class="overflow-hidden rounded-lg border border-default">
          <CadScene
            :frame="picture.frame"
            :part="part"
            :look="look"
            :label="texts.picture(index + 1)"
            :countdown="picture.countdown"
          />
        </div>
        <figcaption class="mt-1.5 flex gap-1.5 text-sm text-toned">
          <span class="font-semibold tabular-nums text-highlighted" aria-hidden="true">{{ index + 1 }}.</span>
          {{ picture.caption }}
        </figcaption>
      </figure>
    </li>
  </ol>
</template>
