<script setup lang="ts">
import type { WorkflowFieldDescriptor } from '@mud/workflow/core';

import FieldReferencePanel from './FieldReferencePanel.vue';

defineOptions({ name: 'FlowReferenceRail' });

withDefaults(
  defineProps<{
    descriptors?: null | readonly WorkflowFieldDescriptor[];
    isDesktop?: boolean;
    selected?: null | string;
    usage?: Record<
      string,
      { assignments: string[]; conditions: string[]; permissions: string[] }
    >;
  }>(),
  { descriptors: null, isDesktop: false, selected: null, usage: () => ({}) },
);

const emit = defineEmits<{ select: [field: string] }>();
</script>

<template>
  <FieldReferencePanel
    v-if="isDesktop"
    class="w-[240px] shrink-0"
    :descriptors="descriptors"
    :selected="selected"
    :usage="usage"
    @select="emit('select', $event)"
  />
</template>
