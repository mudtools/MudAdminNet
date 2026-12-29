<script setup lang="ts">
import type { BranchStep, DecisionAssignment } from '@mud/workflow/core';

import { computed } from 'vue';

import { DeleteOutlined, DownOutlined, UpOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  conditionSummary,
  gatewayLabel,
  SYSTEM_VARIABLES,
} from '@mud/workflow/core';
import { Button, Input, Select, Tag } from 'antdv-next';

import { useBranchCollection } from '../composables/use-branch-collection';
import {
  findBranchParent,
  findStep,
  useFlowEditor,
} from '../composables/use-flow-editor';
import ConditionEditor from './ConditionEditor.vue';

defineOptions({ name: 'BranchPanel' });

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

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

// 分支增删、默认判定、删除确认统一走同一套实现，与画布行保持一致
const {
  add,
  addDefault,
  isDefaultBranch,
  missingDefault,
  move: moveBranch,
  remove,
  select,
} = useBranchCollection(() => block.value);

/** 排序能力与画布行一致：默认分支（其他情况）不参与上下移动 */
function canMoveUp(index: number, branchId: string): boolean {
  if (!block.value || editor.disabled) return false;
  const branch = block.value.branches.find((item) => item.id === branchId);
  return Boolean(branch && !isDefaultBranch(branch) && index > 0);
}

function canMoveDown(index: number, branchId: string): boolean {
  if (!block.value || editor.disabled) return false;
  const branch = block.value.branches.find((item) => item.id === branchId);
  return Boolean(
    branch &&
    !isDefaultBranch(branch) &&
    index < block.value!.branches.length - 1 &&
    !isDefaultBranch(block.value!.branches[index + 1]!),
  );
}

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
      options.push({
        label: t('pages.workflow.mimic.branchPanel.configured', {
          value: row.variable,
        }),
        value: row.variable,
      });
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

function branchErrors(branchId: string): string[] {
  return editor.issues.value
    .filter((issue) => issue.level === 'error' && issue.branchId === branchId)
    .map((issue) => issue.message);
}

function handleRemoveBlock() {
  if (block.value) editor.remove(block.value.id);
}
</script>

<template>
  <div v-if="block" class="flex flex-col gap-3">
    <h3 class="text-sm font-semibold">
      {{
        block.decision
          ? block.name || $t('pages.workflow.mimic.branchPanel.titleRuleSet')
          : gatewayLabel(block.gateway)
      }}
    </h3>
    <div class="flex flex-wrap items-center gap-2">
      <Tag color="orange">
        {{
          block.decision
            ? $t('pages.workflow.mimic.branchPanel.countRules', {
                count: block.branches.length,
              })
            : $t('pages.workflow.mimic.branchPanel.countBranches', {
                count: block.branches.length,
              })
        }}
      </Tag>
      <span class="text-muted-foreground text-xs">
        {{
          block.decision
            ? $t('pages.workflow.mimic.branchPanel.matchDecision')
            : $t('pages.workflow.mimic.branchPanel.match')
        }}
      </span>
    </div>
    <div v-if="block.decision" class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.branchPanel.ruleSetName')
      }}</span>
      <Input
        :value="block.name"
        :disabled="editor.disabled"
        @update:value="updateBlockName"
      />
    </div>
    <div class="flex flex-col gap-2">
      <div
        v-for="(branch, index) in block.branches"
        :key="branch.id"
        role="button"
        tabindex="0"
        class="border-border hover:bg-muted/40 flex items-center gap-2 rounded-md border px-2 py-2 text-left"
        :class="isDefaultBranch(branch) ? 'bg-muted/40 border-dashed' : ''"
        @click="select(branch.id, index)"
        @keydown.enter="select(branch.id, index)"
      >
        <span class="text-xs font-medium">
          {{
            block.decision
              ? isDefaultBranch(branch)
                ? $t('pages.workflow.mimic.branchPanel.elseRule')
                : $t('pages.workflow.mimic.branchPanel.rule', {
                    index: index + 1,
                  })
              : isDefaultBranch(branch)
                ? $t('pages.workflow.mimic.branchPanel.defaultCondition')
                : $t('pages.workflow.mimic.branchPanel.condition', {
                    index: index + 1,
                  })
          }}
        </span>
        <Tag v-if="isDefaultBranch(branch)" color="blue">
          {{ $t('pages.workflow.mimic.branchPanel.otherCase') }}
        </Tag>
        <span class="bg-muted text-muted-foreground rounded px-1 text-[11px]">
          {{
            block.decision
              ? $t('pages.workflow.mimic.branchPanel.matchOrder', {
                  index: index + 1,
                })
              : $t('pages.workflow.mimic.branchPanel.priority', {
                  index: index + 1,
                })
          }}
        </span>
        <span class="text-muted-foreground min-w-0 flex-1 truncate text-xs">
          {{
            isDefaultBranch(branch)
              ? block.decision
                ? $t('pages.workflow.mimic.branchPanel.summaryDecisionDefault')
                : $t('pages.workflow.mimic.branchPanel.summaryDefault')
              : conditionSummary(branch.condition)
          }}
        </span>
        <span class="text-muted-foreground text-xs">
          {{
            $t('pages.workflow.mimic.branchPanel.steps', {
              count: branch.steps.length,
            })
          }}
        </span>
        <span
          v-if="branchErrors(branch.id).length > 0"
          class="shrink-0 text-xs text-red-500"
        >
          {{ branchErrors(branch.id)[0] }}
        </span>
        <div v-if="!editor.disabled" class="flex shrink-0 items-center">
          <Button
            type="text"
            size="small"
            class="!size-6 !p-0"
            :disabled="!canMoveUp(index, branch.id)"
            :aria-label="$t('pages.workflow.mimic.branchRow.moveUp')"
            @click.stop="moveBranch(branch.id, -1)"
          >
            <template #icon><UpOutlined class="text-xs" /></template>
          </Button>
          <Button
            type="text"
            size="small"
            class="!size-6 !p-0"
            :disabled="!canMoveDown(index, branch.id)"
            :aria-label="$t('pages.workflow.mimic.branchRow.moveDown')"
            @click.stop="moveBranch(branch.id, 1)"
          >
            <template #icon><DownOutlined class="text-xs" /></template>
          </Button>
          <Button
            type="text"
            size="small"
            danger
            class="!size-6 !p-0"
            :aria-label="$t('pages.workflow.mimic.branchRow.deleteBranch')"
            @click.stop="remove(branch.id)"
          >
            <template #icon><DeleteOutlined class="text-xs" /></template>
          </Button>
        </div>
      </div>
    </div>
    <Button v-if="!editor.disabled" dashed block @click="add">
      {{
        block.decision
          ? $t('pages.workflow.mimic.branchPanel.addRule')
          : $t('pages.workflow.mimic.branchPanel.addCondition')
      }}
    </Button>
    <Button
      v-if="!editor.disabled && missingDefault"
      type="dashed"
      block
      @click="addDefault"
    >
      {{ $t('pages.workflow.mimic.branchPanel.addOtherCase') }}
    </Button>
    <Button v-if="!editor.disabled" danger block @click="handleRemoveBlock">
      {{ $t('pages.workflow.mimic.branchPanel.deleteBlock') }}
    </Button>
  </div>

  <div v-else-if="conditionRow" class="flex flex-col gap-4">
    <h3 class="text-sm font-semibold">
      {{
        conditionRow.host.decision
          ? $t('pages.workflow.mimic.branchPanel.configTitle')
          : $t('pages.workflow.mimic.branchPanel.conditionTitle')
      }}
    </h3>
    <div class="flex flex-wrap items-center gap-2">
      <Tag color="orange">
        {{
          conditionRow.host.decision
            ? $t('pages.workflow.mimic.branchPanel.matchOrder', {
                index: conditionRow.index + 1,
              })
            : $t('pages.workflow.mimic.branchPanel.priority', {
                index: conditionRow.index + 1,
              })
        }}
      </Tag>
      <Tag v-if="isDefaultBranch(conditionRow.branch)">
        {{
          conditionRow.host.decision
            ? $t('pages.workflow.mimic.branchPanel.elseRule')
            : $t('pages.workflow.mimic.branchPanel.defaultCondition')
        }}
      </Tag>
      <span
        v-if="isDefaultBranch(conditionRow.branch)"
        class="text-muted-foreground text-xs"
      >
        {{
          conditionRow.host.decision
            ? $t('pages.workflow.mimic.branchPanel.summaryDecisionDefault')
            : $t('pages.workflow.mimic.branchPanel.summaryDefault')
        }}
      </span>
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.branchPanel.branchName')
      }}</span>
      <Input
        :value="conditionRow.branch.name"
        :disabled="editor.disabled"
        @update:value="
          (value: string) => updateName(conditionRow!.branch.id, value)
        "
      />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.branchPanel.branchType')
      }}</span>
      <Tag color="orange">
        {{
          conditionRow.host.decision
            ? $t('pages.workflow.mimic.branchPanel.titleRuleSet')
            : gatewayLabel(conditionRow.host.gateway)
        }}
      </Tag>
    </div>
    <!-- 默认分支（其他情况）/ else 规则不允许配置条件：
         一旦填入真实条件就会变成普通分支，导致发布门禁必然拒绝。 -->
    <ConditionEditor
      v-if="
        conditionRow.host.gateway !== 'parallel' &&
        !isDefaultBranch(conditionRow.branch)
      "
      :model-value="conditionRow.branch.condition ?? ''"
      :field-descriptors="fieldDescriptors"
      :disabled="editor.disabled"
      @update:model-value="
        (value: string) => updateCondition(conditionRow!.branch.id, value)
      "
    />
    <div
      v-else-if="conditionRow.host.gateway === 'parallel'"
      class="text-muted-foreground text-xs"
    >
      {{ $t('pages.workflow.mimic.branchPanel.parallelHint') }}
    </div>
    <div v-else class="text-muted-foreground text-xs">
      {{
        conditionRow.host.decision
          ? $t('pages.workflow.mimic.branchPanel.elseNoConditionHint')
          : $t('pages.workflow.mimic.branchPanel.defaultNoConditionHint')
      }}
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
        <span class="text-xs font-medium">{{
          $t('pages.workflow.mimic.branchPanel.assignments')
        }}</span>
        <Button
          v-if="!editor.disabled"
          type="link"
          size="small"
          @click="addAssignment(conditionRow!.branch.id)"
        >
          {{ $t('pages.workflow.mimic.branchPanel.addAssignment') }}
        </Button>
      </div>
      <span class="text-muted-foreground text-xs">
        {{ $t('pages.workflow.mimic.branchPanel.assignmentHint') }}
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
          :placeholder="$t('pages.workflow.mimic.branchPanel.targetField')"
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
          {{ $t('pages.workflow.mimic.branchPanel.delete') }}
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
      @click="remove(conditionRow.branch.id)"
    >
      {{
        conditionRow.host.decision
          ? $t('pages.workflow.mimic.branchPanel.deleteRule')
          : $t('pages.workflow.mimic.branchPanel.deleteBranch')
      }}
    </Button>
  </div>
</template>
