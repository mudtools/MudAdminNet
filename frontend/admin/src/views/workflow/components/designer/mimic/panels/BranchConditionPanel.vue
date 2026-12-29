<script setup lang="ts">
import type {
  Branch,
  BranchStep,
  DecisionAssignment,
} from '@mud/workflow/core';

import { computed } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { gatewayLabel, SYSTEM_VARIABLES } from '@mud/workflow/core';
import { Button, Input, Select, Tag } from 'antdv-next';

import { useBranchCollection } from '../composables/use-branch-collection';
import {
  findBranchParent,
  useFlowEditor,
} from '../composables/use-flow-editor';
import ConditionEditor from './ConditionEditor.vue';

defineOptions({ name: 'BranchConditionPanel' });

const props = defineProps<{
  branch: Branch;
  host: BranchStep;
  index: number;
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const editor = useFlowEditor();
const fieldDescriptors = computed(() => editor.fieldDescriptors.value);
const { isDefaultBranch, remove } = useBranchCollection(() => props.host);

const branchIssues = computed(() =>
  editor.issues.value.filter(
    (issue) => issue.level === 'error' && issue.branchId === props.branch.id,
  ),
);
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
  for (const row of props.branch.assignments ?? []) {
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

function updateCondition(condition: string) {
  editor.updateBranch(props.branch.id, { condition });
}

function updateName(name: string) {
  editor.commit(
    (draft) => {
      const row = findBranchParent(draft.steps, props.branch.id);
      if (row) row.branch.name = name;
    },
    { historyKey: `branch.name.${props.branch.id}` },
  );
}

function updateAssignments(rows: DecisionAssignment[]) {
  editor.updateBranch(props.branch.id, { assignments: rows });
}

function addAssignment() {
  const rows = props.branch.assignments ?? [];
  updateAssignments([...rows, { variable: '', expression: '' }]);
}

function patchAssignment(index: number, patch: Partial<DecisionAssignment>) {
  const rows = props.branch.assignments ?? [];
  updateAssignments(
    rows.map((row, rowIndex) =>
      rowIndex === index ? { ...row, ...patch } : row,
    ),
  );
}

function removeAssignment(index: number) {
  const rows = props.branch.assignments ?? [];
  updateAssignments(rows.filter((_, rowIndex) => rowIndex !== index));
}
</script>

<template>
  <div class="flex flex-col gap-4">
    <h3 class="text-sm font-semibold">
      {{
        host.decision
          ? $t('pages.workflow.mimic.branchPanel.configTitle')
          : $t('pages.workflow.mimic.branchPanel.conditionTitle')
      }}
    </h3>
    <div class="flex flex-wrap items-center gap-2">
      <Tag color="orange">
        {{
          host.decision
            ? $t('pages.workflow.mimic.branchPanel.matchOrder', {
                index: index + 1,
              })
            : $t('pages.workflow.mimic.branchPanel.priority', {
                index: index + 1,
              })
        }}
      </Tag>
      <Tag v-if="isDefaultBranch(branch)">
        {{
          host.decision
            ? $t('pages.workflow.mimic.branchPanel.elseRule')
            : $t('pages.workflow.mimic.branchPanel.defaultCondition')
        }}
      </Tag>
      <span
        v-if="isDefaultBranch(branch)"
        class="text-muted-foreground text-xs"
      >
        {{
          host.decision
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
        :value="branch.name"
        :disabled="editor.disabled"
        @update:value="updateName"
      />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.branchPanel.branchType')
      }}</span>
      <Tag color="orange">
        {{
          host.decision
            ? $t('pages.workflow.mimic.branchPanel.titleRuleSet')
            : gatewayLabel(host.gateway)
        }}
      </Tag>
    </div>
    <ConditionEditor
      v-if="host.gateway !== 'parallel' && !isDefaultBranch(branch)"
      :model-value="branch.condition ?? ''"
      :field-descriptors="fieldDescriptors"
      :disabled="editor.disabled"
      @update:model-value="updateCondition"
    />
    <div
      v-else-if="host.gateway === 'parallel'"
      class="text-muted-foreground text-xs"
    >
      {{ $t('pages.workflow.mimic.branchPanel.parallelHint') }}
    </div>
    <div v-else class="text-muted-foreground text-xs">
      {{
        host.decision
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
    <div v-if="host.decision" class="flex flex-col gap-2 border-t pt-3">
      <div class="flex items-center justify-between">
        <span class="text-xs font-medium">{{
          $t('pages.workflow.mimic.branchPanel.assignments')
        }}</span>
        <Button
          v-if="!editor.disabled"
          type="link"
          size="small"
          @click="addAssignment"
        >
          {{ $t('pages.workflow.mimic.branchPanel.addAssignment') }}
        </Button>
      </div>
      <span class="text-muted-foreground text-xs">
        {{ $t('pages.workflow.mimic.branchPanel.assignmentHint') }}
      </span>
      <div
        v-for="(assignment, assignmentIndex) in branch.assignments ?? []"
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
              patchAssignment(assignmentIndex, {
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
              patchAssignment(assignmentIndex, { expression: value })
          "
        />
        <Button
          v-if="!editor.disabled"
          type="text"
          size="small"
          danger
          @click="removeAssignment(assignmentIndex)"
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
    <Button v-if="!editor.disabled" danger block @click="remove(branch.id)">
      {{
        host.decision
          ? $t('pages.workflow.mimic.branchPanel.deleteRule')
          : $t('pages.workflow.mimic.branchPanel.deleteBranch')
      }}
    </Button>
  </div>
</template>
