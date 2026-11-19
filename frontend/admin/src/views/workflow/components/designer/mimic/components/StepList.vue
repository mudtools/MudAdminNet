<script setup lang="ts">
import type Sortable from 'sortablejs';

import type { FlowStep } from '../model/types';

import { onBeforeUnmount, onMounted, ref } from 'vue';

import { useSortable } from '@/core/composables/use-sortable';

import { useFlowEditor } from '../composables/use-flow-editor';
import ApprovalCard from './ApprovalCard.vue';
import BranchBlock from './BranchBlock.vue';
import InsertLine from './InsertLine.vue';

defineOptions({ name: 'StepList' });

const props = withDefaults(
  defineProps<{
    depth?: number;
    parentId: string;
    steps: FlowStep[];
  }>(),
  { depth: 0 },
);

const editor = useFlowEditor();
const containerRef = ref<HTMLElement>();
let sortable: null | Sortable = null;

onMounted(async () => {
  if (!containerRef.value) return;
  const { initializeSortable } = useSortable(containerRef.value, {
    animation: 150,
    delay: 200,
    delayOnTouchOnly: true,
    draggable: '[data-step-id]',
    handle: '.drag-handle',
    onEnd(event) {
      if (
        event.oldIndex === undefined ||
        event.newIndex === undefined ||
        event.oldIndex === event.newIndex
      ) {
        return;
      }
      editor.move(props.parentId, event.oldIndex, event.newIndex);
    },
  });
  sortable = await initializeSortable();
});

onBeforeUnmount(() => {
  sortable?.destroy();
  sortable = null;
});

function allowInsertAfter(step: FlowStep): boolean {
  return !(step.kind === 'branch' && step.gateway !== 'serial');
}
</script>

<template>
  <div ref="containerRef" class="flex flex-col">
    <InsertLine
      v-if="steps.length === 0"
      compact
      :index="0"
      :parent-id="parentId"
    />
    <template v-for="(step, index) in steps" :key="step.id">
      <InsertLine v-if="index === 0" :index="0" :parent-id="parentId" />
      <ApprovalCard
        v-if="step.kind === 'approval'"
        :index="index"
        :length="steps.length"
        :parent-id="parentId"
        :step="step"
      />
      <BranchBlock v-else :step="step">
        <template #branch="{ branch }">
          <StepList
            :depth="depth + 1"
            :parent-id="branch.id"
            :steps="branch.steps"
          />
        </template>
      </BranchBlock>
      <InsertLine
        v-if="allowInsertAfter(step)"
        :index="index + 1"
        :parent-id="parentId"
      />
    </template>
  </div>
</template>
