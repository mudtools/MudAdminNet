<script setup lang="ts">
import type { BranchStep } from '../model/types';

import { computed } from 'vue';

import { Button, Input, Tag } from 'antdv-next';

import {
  findBranchParent,
  findStep,
  useFlowEditor,
} from '../composables/use-flow-editor';
import { conditionSummary } from '../model/condition';
import { gatewayLabel } from '../model/summary';
import ConditionEditor from './ConditionEditor.vue';

defineOptions({ name: 'BranchPanel' });

const editor = useFlowEditor();
const selection = editor.selection;
const document = editor.document;

const block = computed<BranchStep | null>(() => {
  if (selection.value.type !== 'branch') return null;
  const step = findStep(document.value.steps, selection.value.id);
  return step && step.kind === 'branch' ? step : null;
});

const conditionRow = computed(() => {
  if (selection.value.type !== 'condition') return null;
  return findBranchParent(document.value.steps, selection.value.branchId);
});

function updateCondition(branchId: string, condition: string) {
  editor.updateBranch(branchId, { condition });
}

function updateName(branchId: string, name: string) {
  editor.commit(
    (draft) => {
      const row = findBranchParent(draft.steps, branchId);
      if (row) row.branch.name = name;
    },
    { historyKey: `branch.name.${branchId}` },
  );
}

function handleSelectCondition(branchId: string, index: number) {
  editor.select({ type: 'condition', branchId, branchIndex: index });
}

function handleAdd() {
  if (block.value) editor.addBranch(block.value.id);
}

function handleRemove(branchId: string) {
  editor.removeCondition(branchId);
}

function handleRemoveBlock() {
  if (block.value) editor.remove(block.value.id);
}
</script>

<template>
  <div v-if="block" class="flex flex-col gap-3">
    <h3 class="text-sm font-semibold">{{ gatewayLabel(block.gateway) }}</h3>
    <Tag color="orange">{{ block.branches.length }} 条分支</Tag>
    <div class="flex flex-col gap-2">
      <button
        v-for="(branch, index) in block.branches"
        :key="branch.id"
        type="button"
        class="border-border hover:bg-muted/40 flex items-center gap-2 rounded-md border px-2 py-2 text-left"
        @click="handleSelectCondition(branch.id, index)"
      >
        <span class="text-xs font-medium">
          {{ branch.name || `分支${index + 1}` }}
        </span>
        <span class="text-muted-foreground min-w-0 flex-1 truncate text-xs">
          {{ conditionSummary(branch.condition) }}
        </span>
        <span class="text-muted-foreground text-xs">
          {{ branch.steps.length }} 步
        </span>
      </button>
    </div>
    <Button v-if="!editor.disabled" dashed block @click="handleAdd">
      添加分支
    </Button>
    <Button v-if="!editor.disabled" danger block @click="handleRemoveBlock">
      删除分支块
    </Button>
  </div>

  <div v-else-if="conditionRow" class="flex flex-col gap-4">
    <h3 class="text-sm font-semibold">分支条件</h3>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">分支名称</span>
      <Input
        :value="conditionRow.branch.name"
        :disabled="editor.disabled"
        @update:value="
          (value: string) => updateName(conditionRow!.branch.id, value)
        "
      />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">所属分支类型</span>
      <Tag color="orange">{{ gatewayLabel(conditionRow.host.gateway) }}</Tag>
    </div>
    <ConditionEditor
      v-if="conditionRow.host.gateway !== 'parallel'"
      :model-value="conditionRow.branch.condition ?? ''"
      :disabled="editor.disabled"
      @update:model-value="
        (value: string) => updateCondition(conditionRow!.branch.id, value)
      "
    />
    <div v-else class="text-muted-foreground text-xs">
      并行分支不区分条件，所有分支同时执行。
    </div>
    <Button
      v-if="!editor.disabled"
      danger
      block
      @click="handleRemove(conditionRow.branch.id)"
    >
      删除该分支
    </Button>
  </div>
</template>
