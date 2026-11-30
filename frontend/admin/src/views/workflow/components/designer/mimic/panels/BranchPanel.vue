<script setup lang="ts">
import type { BranchStep, DecisionAssignment } from '@mud/workflow/core';

import { computed } from 'vue';

import {
  conditionSummary,
  gatewayLabel,
  SYSTEM_VARIABLES,
} from '@mud/workflow/core';
import { Button, Input, Modal, Select, Tag } from 'antdv-next';

import {
  findBranchParent,
  findStep,
  useFlowEditor,
} from '../composables/use-flow-editor';
import ConditionEditor from './ConditionEditor.vue';

defineOptions({ name: 'BranchPanel' });

const editor = useFlowEditor();
const selection = editor.selection;
const document = editor.document;
const fieldDescriptors = computed(() => editor.fieldDescriptors.value);

const block = computed<BranchStep | null>(() => {
  if (selection.value.type !== 'branch') return null;
  const step = findStep(document.value.steps, selection.value.id);
  return step && step.kind === 'branch' ? step : null;
});

const conditionRow = computed(() => {
  if (selection.value.type !== 'condition') return null;
  return findBranchParent(document.value.steps, selection.value.branchId);
});

const branchIssues = computed(() => {
  const branchId = conditionRow.value?.branch.id;
  if (!branchId) return [];
  return editor.issues.value.filter(
    (issue) => issue.level === 'error' && issue.branchId === branchId,
  );
});
const conditionIssues = computed(() =>
  branchIssues.value.filter((issue) => issue.field === 'condition'),
);
const assignmentIssues = computed(() =>
  branchIssues.value.filter((issue) => issue.field === 'assignments'),
);
const assignmentFieldOptions = computed(() => {
  const options = [
    ...SYSTEM_VARIABLES.map((item) => ({
      label: `${item.label}（${item.value}）`,
      value: item.value,
    })),
    ...(fieldDescriptors.value ?? [])
      .filter((field) => field.permissionable && !field.serverOwned)
      .map((field) => ({
        label: `${field.title} (${field.path})`,
        value: field.path,
      })),
  ];
  const known = new Set(options.map((item) => item.value));
  for (const row of conditionRow.value?.branch.assignments ?? []) {
    if (row.variable && !known.has(row.variable)) {
      options.push({ label: `已配置：${row.variable}`, value: row.variable });
    }
  }
  return options;
});

function updateCondition(branchId: string, condition: string) {
  editor.updateBranch(branchId, { condition });
}

function updateBlockName(name: string) {
  if (!block.value) return;
  const stepId = block.value.id;
  editor.commit(
    (draft) => {
      const step = findStep(draft.steps, stepId);
      if (step && step.kind === 'branch') step.name = name;
    },
    { historyKey: `branch.block.name.${stepId}` },
  );
}

function updateAssignments(branchId: string, rows: DecisionAssignment[]) {
  editor.updateBranch(branchId, { assignments: rows });
}

function addAssignment(branchId: string) {
  const rows = conditionRow.value?.branch.assignments ?? [];
  updateAssignments(branchId, [...rows, { variable: '', expression: '' }]);
}

function patchAssignment(
  branchId: string,
  index: number,
  patch: Partial<DecisionAssignment>,
) {
  const rows = conditionRow.value?.branch.assignments ?? [];
  updateAssignments(
    branchId,
    rows.map((row, rowIndex) =>
      rowIndex === index ? { ...row, ...patch } : row,
    ),
  );
}

function removeAssignment(branchId: string, index: number) {
  const rows = conditionRow.value?.branch.assignments ?? [];
  updateAssignments(
    branchId,
    rows.filter((_, rowIndex) => rowIndex !== index),
  );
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

function handleAddDefault() {
  if (block.value) editor.addDefaultBranch(block.value.id);
}

function handleRemove(branchId: string) {
  const branch = block.value?.branches.find((item) => item.id === branchId);
  const isDefault = branch?.condition !== undefined && !branch.condition.trim();
  if (isDefault) {
    const decision = Boolean(block.value?.decision);
    Modal.confirm({
      title: decision ? '删除 else 规则' : '删除默认条件',
      content: decision
        ? '删除后规则全部未命中时将无兜底分支，确认删除？'
        : '删除后未命中任何条件时将无分支可走，确认删除？',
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

const missingDefault = computed(
  () =>
    Boolean(block.value) &&
    block.value?.gateway === 'serial' &&
    !block.value.decision &&
    !block.value.branches.some((branch) => isDefaultBranch(branch.condition)),
);

function handleRemoveBlock() {
  if (block.value) editor.remove(block.value.id);
}
</script>

<template>
  <div v-if="block" class="flex flex-col gap-3">
    <h3 class="text-sm font-semibold">
      {{
        block.decision ? block.name || '规则集' : gatewayLabel(block.gateway)
      }}
    </h3>
    <div class="flex flex-wrap items-center gap-2">
      <Tag color="orange">
        {{ block.branches.length }}
        {{ block.decision ? ' 条规则' : ' 条分支' }}
      </Tag>
      <span class="text-muted-foreground text-xs">
        {{
          block.decision
            ? '自上而下匹配，首个命中写变量并生效；未命中走 else'
            : '自上而下匹配，第一个命中生效'
        }}
      </span>
    </div>
    <div v-if="block.decision" class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">规则集名称</span>
      <Input
        :value="block.name"
        :disabled="editor.disabled"
        @update:value="updateBlockName"
      />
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
            block.decision
              ? isDefaultBranch(branch.condition)
                ? 'else 规则'
                : `规则${index + 1}`
              : isDefaultBranch(branch.condition)
                ? '默认条件'
                : `条件${index + 1}`
          }}
        </span>
        <Tag v-if="isDefaultBranch(branch.condition)" color="blue">
          其他情况
        </Tag>
        <span class="bg-muted text-muted-foreground rounded px-1 text-[11px]">
          {{ block.decision ? `匹配${index + 1}` : `优先级${index + 1}` }}
        </span>
        <span class="text-muted-foreground min-w-0 flex-1 truncate text-xs">
          {{
            isDefaultBranch(branch.condition)
              ? block.decision
                ? '未命中任何规则时进入此分支'
                : '其他条件进入此分支'
              : conditionSummary(branch.condition)
          }}
        </span>
        <span class="text-muted-foreground text-xs">
          {{ branch.steps.length }} 步
        </span>
      </button>
    </div>
    <Button v-if="!editor.disabled" dashed block @click="handleAdd">
      {{ block.decision ? '添加规则' : '添加条件' }}
    </Button>
    <Button
      v-if="!editor.disabled && missingDefault"
      type="dashed"
      block
      @click="handleAddDefault"
    >
      添加其他情况分支
    </Button>
    <Button v-if="!editor.disabled" danger block @click="handleRemoveBlock">
      删除分支块
    </Button>
  </div>

  <div v-else-if="conditionRow" class="flex flex-col gap-4">
    <h3 class="text-sm font-semibold">
      {{ conditionRow.host.decision ? '规则配置' : '分支条件' }}
    </h3>
    <div class="flex flex-wrap items-center gap-2">
      <Tag color="orange">
        {{
          conditionRow.host.decision
            ? `匹配顺序${conditionRow.index + 1}`
            : `优先级${conditionRow.index + 1}`
        }}
      </Tag>
      <Tag v-if="isDefaultBranch(conditionRow.branch.condition)">
        {{ conditionRow.host.decision ? 'else 规则' : '默认条件' }}
      </Tag>
      <span
        v-if="isDefaultBranch(conditionRow.branch.condition)"
        class="text-muted-foreground text-xs"
      >
        {{
          conditionRow.host.decision
            ? '未命中任何规则时进入此分支'
            : '其他条件进入此分支'
        }}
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
      <Tag color="orange">
        {{
          conditionRow.host.decision
            ? '规则集'
            : gatewayLabel(conditionRow.host.gateway)
        }}
      </Tag>
    </div>
    <ConditionEditor
      v-if="conditionRow.host.gateway !== 'parallel'"
      :model-value="conditionRow.branch.condition ?? ''"
      :field-descriptors="fieldDescriptors"
      :disabled="editor.disabled"
      @update:model-value="
        (value: string) => updateCondition(conditionRow!.branch.id, value)
      "
    />
    <div v-else class="text-muted-foreground text-xs">
      并行分支不区分条件，所有分支同时执行。
    </div>
    <div v-if="conditionIssues.length > 0" class="flex flex-col gap-1">
      <span
        v-for="issue in conditionIssues"
        :key="issue.message"
        class="text-xs text-red-500"
      >
        {{ issue.message }}
      </span>
    </div>
    <div
      v-if="conditionRow.host.decision"
      class="flex flex-col gap-2 border-t pt-3"
    >
      <div class="flex items-center justify-between">
        <span class="text-xs font-medium">命中后赋值</span>
        <Button
          v-if="!editor.disabled"
          type="link"
          size="small"
          @click="addAssignment(conditionRow!.branch.id)"
        >
          添加赋值
        </Button>
      </div>
      <span class="text-muted-foreground text-xs">
        变量 = 表达式；表达式支持 ${变量} 取值、#{...} 计算与纯文本
      </span>
      <div
        v-for="(assignment, assignmentIndex) in conditionRow.branch
          .assignments ?? []"
        :key="assignmentIndex"
        class="flex items-center gap-1"
      >
        <Select
          :value="assignment.variable || undefined"
          :disabled="editor.disabled"
          :status="assignmentIssues.length > 0 ? 'error' : undefined"
          placeholder="目标字段"
          class="!w-40"
          show-search
          allow-clear
          option-filter-prop="label"
          :options="assignmentFieldOptions"
          @update:value="
            (value: unknown) =>
              patchAssignment(conditionRow!.branch.id, assignmentIndex, {
                variable:
                  value === null || value === undefined ? '' : String(value),
              })
          "
        />
        <span class="text-muted-foreground text-xs">=</span>
        <Input
          :value="assignment.expression"
          :disabled="editor.disabled"
          :status="assignmentIssues.length > 0 ? 'error' : undefined"
          placeholder="${amount} * 0.1"
          @update:value="
            (value: string) =>
              patchAssignment(conditionRow!.branch.id, assignmentIndex, {
                expression: value,
              })
          "
        />
        <Button
          v-if="!editor.disabled"
          type="text"
          size="small"
          danger
          @click="removeAssignment(conditionRow!.branch.id, assignmentIndex)"
        >
          删除
        </Button>
      </div>
      <div v-if="assignmentIssues.length > 0" class="flex flex-col gap-1">
        <span
          v-for="issue in assignmentIssues"
          :key="issue.message"
          class="text-xs text-red-500"
        >
          {{ issue.message }}
        </span>
      </div>
    </div>
    <Button
      v-if="!editor.disabled"
      danger
      block
      @click="handleRemove(conditionRow.branch.id)"
    >
      {{ conditionRow.host.decision ? '删除该规则' : '删除该分支' }}
    </Button>
  </div>
</template>
