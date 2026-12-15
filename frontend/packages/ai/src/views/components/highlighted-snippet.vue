<script setup lang="ts">
import type { AiHighlightRange } from '@mud/contracts/ai';

import { computed } from 'vue';

import { buildHighlightSegments } from './highlight-segments';

const props = defineProps<{
  ranges?: null | readonly AiHighlightRange[];
  /** 展示用片段（可能已脱敏）；命中区间相对该文本 */
  text: string;
}>();

const segments = computed(() =>
  buildHighlightSegments(props.text, props.ranges),
);
</script>

<template>
  <span class="highlighted-snippet">
    <template v-for="(segment, index) in segments" :key="index">
      <mark
        v-if="segment.highlight"
        class="bg-amber-200 text-inherit dark:bg-amber-500/40 dark:text-amber-50"
        >{{ segment.text }}</mark
      >
      <template v-else>{{ segment.text }}</template>
    </template>
  </span>
</template>
