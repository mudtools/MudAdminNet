<script setup lang="ts">
import type { BranchStep } from '@mud/workflow/core';

import { computed } from 'vue';

import { DeleteOutlined, DownOutlined, UpOutlined } from '@antdv-next/icons';
import { conditionSummary, gatewayLabel } from '@mud/workflow/core';
import { Button, Input, Tag } from 'antdv-next';

import { useBranchCollection } from '../composables/use-branch-collection';
import {
  findBranchParent,
  findStep,
  useFlowEditor,
} from '../composables/use-flow-editor';
import BranchConditionPanel from './BranchConditionPanel.vue';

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

  <BranchConditionPanel
    v-else-if="conditionRow"
    :branch="conditionRow.branch"
    :host="conditionRow.host"
    :index="conditionRow.index"
  />
</template>
