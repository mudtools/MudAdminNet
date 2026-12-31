<script setup lang="ts">
import type { FlowStep } from '@mud/workflow/core';

import { onBeforeUnmount, onMounted, ref } from 'vue';

import { useSortable } from '@mud/core/composables';
import { branchEndCode } from '@mud/workflow/core';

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
let destroySortable: (() => void) | null = null;
let disposed = false;

onMounted(async () => {
  if (!containerRef.value) return;
  const sortableApi = useSortable(containerRef.value, {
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
  destroySortable = sortableApi.destroySortable;
  if (disposed) {
    destroySortable();
    destroySortable = null;
    return;
  }
  try {
    await sortableApi.initializeSortable();
  } catch {
    // 容器在异步初始化完成前卸载时会失败，此时无需保留实例
  }
});

onBeforeUnmount(() => {
  disposed = true;
  destroySortable?.();
  destroySortable = null;
});

function allowInsertAfter(step: FlowStep): boolean {
  if (step.kind !== 'branch') return true;
  // 已直接汇聚到结束节点的分支块后面不能再插入步骤（其余分支块经汇聚网关继续流转）
  return branchEndCode(step) !== (editor.document.value.endCode || 'end');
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
        :index="index + 1"
        :parent-id="parentId"
      />
    </template>
  </div>
</template>
