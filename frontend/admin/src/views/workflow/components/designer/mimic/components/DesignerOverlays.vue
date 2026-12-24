<script setup lang="ts">
import type {
  FieldReference,
  FlowIssue,
  WorkflowFieldDescriptor,
} from '@mud/workflow/core';

import ProblemDrawer from './ProblemDrawer.vue';
import StaleRefDrawer from './StaleRefDrawer.vue';

defineOptions({ name: 'DesignerOverlays' });

withDefaults(
  defineProps<{
    candidates?: readonly WorkflowFieldDescriptor[];
    describe?: (reference: FieldReference) => string;
    issues?: FlowIssue[];
    problemOpen?: boolean;
    refs?: readonly FieldReference[];
    staleCount?: number;
    staleOpen?: boolean;
  }>(),
  {
    candidates: () => [],
    describe: (_reference: FieldReference) => _reference.stepId,
    issues: () => [],
    problemOpen: false,
    refs: () => [],
    staleCount: 0,
    staleOpen: false,
  },
);

const emit = defineEmits<{
  closeProblem: [];
  fixStale: [];
  locateIssue: [issue: FlowIssue];
  locateRef: [reference: FieldReference];
  mapRef: [reference: FieldReference, target: string];
  removeAllRefs: [];
  removeRef: [reference: FieldReference];
  revalidate: [];
  'update:staleOpen': [value: boolean];
}>();

function closeStale() {
  emit('update:staleOpen', false);
}

function removeAll() {
  emit('removeAllRefs');
}
</script>

<template>
  <!-- 页面外层 transition 要求单根：容器不参与布局（display: contents） -->
  <div class="overlays">
    <ProblemDrawer
      :issues="issues"
      :open="problemOpen"
      :stale-count="staleCount"
      @close="emit('closeProblem')"
      @fix="emit('fixStale')"
      @locate="emit('locateIssue', $event)"
      @revalidate="emit('revalidate')"
    />

    <StaleRefDrawer
      :open="staleOpen"
      :candidates="candidates"
      :describe="describe"
      :refs="refs"
      @close="closeStale"
      @locate="emit('locateRef', $event)"
      @map="(reference, target) => emit('mapRef', reference, target)"
      @remove="emit('removeRef', $event)"
      @remove-all="removeAll"
    />
  </div>
</template>

<style lang="scss" scoped>
.overlays {
  display: contents;
}
</style>
