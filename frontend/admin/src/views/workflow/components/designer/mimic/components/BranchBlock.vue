<script setup lang="ts">
import type { Branch, BranchStep } from '@mud/workflow/core';

import { computed } from 'vue';

import { PlusOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { branchEndCode, branchTypeLabel } from '@mud/workflow/core';
import { useMediaQuery } from '@vueuse/core';
import { Button } from 'antdv-next';

import { useBranchCollection } from '../composables/use-branch-collection';
import { useFlowEditor } from '../composables/use-flow-editor';
import BranchRow from './BranchRow.vue';
import NodeCardShell from './NodeCardShell.vue';

defineOptions({ name: 'BranchBlock' });

const props = withDefaults(
  defineProps<{
    /** 嵌套深度：仅顶层分支使用横向泳道，避免宽度膨胀 */
    depth?: number;
    step: BranchStep;
  }>(),
  { depth: 0 },
);

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const editor = useFlowEditor();
const isWide = useMediaQuery('(min-width: 1024px)');
const lane = computed(() => isWide.value && props.depth === 0);

const {
  add,
  isDefaultBranch,
  move: moveBranch,
  remove: removeBranch,
} = useBranchCollection(() => props.step);
const hasDefault = computed(() =>
  props.step.branches.some((branch) => isDefaultBranch(branch)),
);

const selected = computed(
  () =>
    editor.selection.value.type === 'branch' &&
    editor.selection.value.id === props.step.id,
);
const errors = computed(() => editor.errors.value.get(props.step.id) ?? []);
const errorText = computed(() => errors.value.join('；'));
const badge = computed(() => {
  if (props.step.decision) {
    return t('pages.workflow.mimic.branchBlock.badgeRules', {
      count: props.step.branches.length,
      state: hasDefault.value
        ? t('pages.workflow.mimic.branchBlock.stateSet')
        : t('pages.workflow.mimic.branchBlock.stateUnset'),
    });
  }
  return props.step.gateway === 'serial'
    ? t('pages.workflow.mimic.branchBlock.badgeConditions', {
        count: props.step.branches.length,
        state: hasDefault.value
          ? t('pages.workflow.mimic.branchBlock.stateSet')
          : t('pages.workflow.mimic.branchBlock.stateUnset'),
      })
    : t('pages.workflow.mimic.branchBlock.badgeBranches', {
        count: props.step.branches.length,
      });
});
const addLabel = computed(() => {
  if (props.step.decision) return t('pages.workflow.mimic.branchBlock.addRule');
  return props.step.gateway === 'serial'
    ? t('pages.workflow.mimic.branchBlock.addCondition')
    : t('pages.workflow.mimic.branchBlock.addBranch');
});
const matchHint = computed(() => {
  if (props.step.decision) {
    return lane.value
      ? t('pages.workflow.mimic.branchBlock.matchDecisionLane')
      : t('pages.workflow.mimic.branchBlock.matchDecision');
  }
  return lane.value
    ? t('pages.workflow.mimic.branchBlock.matchLane')
    : t('pages.workflow.mimic.branchBlock.match');
});
const convergeHint = computed(() => {
  if (props.step.decision || props.step.gateway === 'serial') return '';
  return branchEndCode(props.step) === (editor.document.value.endCode || 'end')
    ? t('pages.workflow.mimic.branchBlock.convergeEnd')
    : t('pages.workflow.mimic.branchBlock.convergeContinue');
});

function handleSelect() {
  editor.select({ type: 'branch', id: props.step.id });
  editor.openPanelOnSelect?.();
}

function onRowMove(branchId: string, delta: number) {
  moveBranch(branchId, delta);
}

function onRowRemove(branchId: string) {
  removeBranch(branchId);
}

function branchSlotProps(branch: Branch, index: number) {
  return { branch, branchIndex: index };
}
</script>

<template>
  <NodeCardShell
    tone="condition"
    :title="branchTypeLabel(step)"
    :badge="depth > 0 ? '' : badge"
    :error="errorText"
    :selected="selected"
    :disabled="editor.disabled"
    :data-id="step.id"
    show-handle
    @select="handleSelect"
  >
    <template #actions>
      <Button
        v-if="!editor.disabled"
        type="text"
        size="small"
        class="!h-5 !px-1 !text-white/90 hover:!bg-white/15 hover:!text-white"
        :aria-label="addLabel"
        @click.stop="add"
      >
        <template #icon><PlusOutlined /></template>
        <span v-if="depth === 0">{{ addLabel }}</span>
      </Button>
    </template>

    <!-- 横向泳道：桌面端顶层分支 -->
    <div v-if="lane">
      <div
        v-if="step.gateway === 'serial'"
        class="text-muted-foreground mb-1 text-xs"
      >
        {{ matchHint }}
      </div>

      <div
        class="branch-lanes overflow-x-auto"
        role="group"
        :aria-label="$t('pages.workflow.mimic.branchBlock.lanesAria')"
        data-lane-layout="true"
      >
        <div
          class="relative flex w-max items-stretch gap-4 pt-3 pb-3"
          :style="{ '--lane-count': step.branches.length }"
        >
          <span class="branch-bus branch-bus--top" aria-hidden="true" />
          <div
            v-for="(branch, index) in step.branches"
            :key="branch.id"
            class="branch-lane relative w-[280px] shrink-0"
            :data-branch-id="branch.id"
          >
            <BranchRow
              mode="lane"
              :branch="branch"
              :decision="step.decision"
              :index="index"
              :length="step.branches.length"
              :next-default="isDefaultBranch(step.branches[index + 1])"
              @move="onRowMove"
              @remove="onRowRemove"
            >
              <slot name="branch" v-bind="branchSlotProps(branch, index)" />
            </BranchRow>
          </div>
          <span class="branch-bus branch-bus--bottom" aria-hidden="true" />
        </div>
      </div>
      <div v-if="convergeHint" class="text-muted-foreground mt-1 text-xs">
        {{ convergeHint }}
      </div>
    </div>

    <!-- 纵向优先级列表：窄屏或嵌套分支 -->
    <div v-else class="flex flex-col gap-2">
      <div
        v-if="step.gateway === 'serial'"
        class="text-muted-foreground text-xs"
      >
        {{ matchHint }}
      </div>
      <BranchRow
        v-for="(branch, index) in step.branches"
        :key="branch.id"
        :branch="branch"
        :decision="step.decision"
        :index="index"
        :length="step.branches.length"
        :next-default="isDefaultBranch(step.branches[index + 1])"
        @move="onRowMove"
        @remove="onRowRemove"
      >
        <slot name="branch" v-bind="branchSlotProps(branch, index)" />
      </BranchRow>
      <div v-if="convergeHint" class="text-muted-foreground text-xs">
        {{ convergeHint }}
      </div>
    </div>
  </NodeCardShell>
</template>

<style scoped>
.branch-bus {
  position: absolute;
  left: 140px;
  width: calc((var(--lane-count) - 1) * 296px);
  height: 1px;
  pointer-events: none;
  background: var(--border);
}

.branch-bus--top {
  top: 0;
}

.branch-bus--bottom {
  bottom: 0;
}

/* 泳道列到上下 bus 的连接短线 */
.branch-lane::before,
.branch-lane::after {
  position: absolute;
  left: 50%;
  width: 1px;
  height: 12px;
  pointer-events: none;
  content: '';
  background: var(--border);
}

.branch-lane::before {
  top: -12px;
}

.branch-lane::after {
  bottom: -12px;
}
</style>
