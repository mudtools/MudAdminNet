<script setup lang="ts">
import type Sortable from 'sortablejs';

import type { FlowStep } from '../model/types';

import { onBeforeUnmount, onMounted, ref } from 'vue';

import { useSortable } from '@/core/composables/use-sortable';

import { useFlowEditor } from '../composables/use-flow-editor';
import { branchEndCode } from '../model/layout';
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
  if (step.kind !== 'branch') return true;
  // 并行/包含分支，以及已直接汇聚到结束节点的串行分支，后面不能再插入步骤
  if (step.gateway !== 'serial') return false;
  return branchEndCode(step) !== (editor.document.value.endCode || 'end');
}
</script>

<template>
  <div ref="containerRef" class="flex flex-col">
    <InsertLine
      v-if="steps.length === 0"
      compact
      :allow-parallel-branch="depth === 0"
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
      <BranchBlock v-else :depth="depth" :step="step">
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
        :allow-parallel-branch="depth === 0 && index === steps.length - 1"
        :index="index + 1"
        :parent-id="parentId"
      />
    </template>
  </div>
</template>
