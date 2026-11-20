<script setup lang="ts">
import type { BranchStep } from '../model/types';

import { computed } from 'vue';

import { Button, Input, Modal, Tag } from 'antdv-next';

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
  const branch = block.value?.branches.find((item) => item.id === branchId);
  const isDefault = branch?.condition !== undefined && !branch.condition.trim();
  if (isDefault) {
    Modal.confirm({
      title: '删除默认条件',
      content: '删除后未命中任何条件时将无分支可走，确认删除？',
      okText: '删除',
      okType: 'danger',
      cancelText: '取消',
      onOk: () => editor.removeCondition(branchId),
    });
    return;
  }
  editor.removeCondition(branchId);
}

function isDefaultBranch(condition?: string): boolean {
  return condition !== undefined && !condition.trim();
}

function handleRemoveBlock() {
  if (block.value) editor.remove(block.value.id);
}
</script>

<template>
  <div v-if="block" class="flex flex-col gap-3">
    <h3 class="text-sm font-semibold">{{ gatewayLabel(block.gateway) }}</h3>
    <div class="flex flex-wrap items-center gap-2">
      <Tag color="orange">{{ block.branches.length }} 条分支</Tag>
      <span class="text-muted-foreground text-xs">
        自上而下匹配，第一个命中生效
      </span>
    </div>
    <div class="flex flex-col gap-2">
      <button
        v-for="(branch, index) in block.branches"
        :key="branch.id"
        type="button"
        class="border-border hover:bg-muted/40 flex items-center gap-2 rounded-md border px-2 py-2 text-left"
        :class="
          isDefaultBranch(branch.condition) ? 'bg-muted/40 border-dashed' : ''
        "
        @click="handleSelectCondition(branch.id, index)"
      >
        <span class="text-xs font-medium">
          {{
            isDefaultBranch(branch.condition) ? '默认条件' : `条件${index + 1}`
          }}
        </span>
        <span class="bg-muted text-muted-foreground rounded px-1 text-[11px]">
          优先级{{ index + 1 }}
        </span>
        <span class="text-muted-foreground min-w-0 flex-1 truncate text-xs">
          {{
            isDefaultBranch(branch.condition)
              ? '其他条件进入此分支'
              : conditionSummary(branch.condition)
          }}
        </span>
        <span class="text-muted-foreground text-xs">
          {{ branch.steps.length }} 步
        </span>
      </button>
    </div>
    <Button v-if="!editor.disabled" dashed block @click="handleAdd">
      添加条件
    </Button>
    <Button v-if="!editor.disabled" danger block @click="handleRemoveBlock">
      删除分支块
    </Button>
  </div>

  <div v-else-if="conditionRow" class="flex flex-col gap-4">
    <h3 class="text-sm font-semibold">分支条件</h3>
    <div class="flex flex-wrap items-center gap-2">
      <Tag color="orange">优先级{{ conditionRow.index + 1 }}</Tag>
      <Tag v-if="isDefaultBranch(conditionRow.branch.condition)">
        默认条件
      </Tag>
      <span
        v-if="isDefaultBranch(conditionRow.branch.condition)"
        class="text-muted-foreground text-xs"
      >
        其他条件进入此分支
      </span>
    </div>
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
