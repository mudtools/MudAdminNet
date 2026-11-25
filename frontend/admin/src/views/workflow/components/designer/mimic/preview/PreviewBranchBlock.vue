<script setup lang="ts">
import type { PreviewRuntime } from '../composables/use-preview-model';
import type { Branch, BranchStep } from '../model/types';

import { computed } from 'vue';

import { ApartmentOutlined } from '@antdv-next/icons';
import { useMediaQuery } from '@vueuse/core';
import { Tag } from 'antdv-next';

import { branchStatus } from '../composables/use-preview-model';
import { conditionSummary } from '../model/condition';
import { branchTypeLabel } from '../model/summary';

defineOptions({ name: 'PreviewBranchBlock' });

const props = withDefaults(
  defineProps<{
    /** 嵌套深度：仅顶层分支使用横向泳道 */
    depth?: number;
    expanded?: boolean;
    runtime?: PreviewRuntime;
    step: BranchStep;
  }>(),
  { depth: 0, expanded: true, runtime: undefined },
);

const isWide = useMediaQuery('(min-width: 1024px)');
const lane = computed(() => isWide.value && props.depth === 0);

function branchHit(branch: Branch): boolean {
  if (!props.runtime) return false;
  return branchStatus(branch.steps, props.runtime) > 0;
}

const title = computed(() => branchTypeLabel(props.step));
const branchLabel = (branch: Branch, index: number) => {
  if (!props.step.decision) return branch.name || `分支${index + 1}`;
  return branch.condition !== undefined && !branch.condition.trim()
    ? 'else 规则'
    : `规则${index + 1}`;
};
const branchSummary = (branch: Branch) => {
  if (props.step.decision) {
    if (branch.condition !== undefined && !branch.condition.trim()) {
      return '未命中任何规则时进入此分支';
    }
  }
  return branch.condition === undefined
    ? '并行执行'
    : conditionSummary(branch.condition);
};
</script>

<template>
  <div class="bg-card border-border overflow-hidden rounded-lg border">
    <div class="bg-muted/40 flex items-center gap-2 px-3 py-2">
      <span
        class="flex size-7 items-center justify-center rounded-full bg-amber-500/10 text-amber-600"
      >
        <ApartmentOutlined class="text-xs" />
      </span>
      <span class="text-sm font-medium">{{ title }}</span>
      <span class="text-muted-foreground text-xs">
        {{ step.branches.length }} {{ step.decision ? '条规则' : '条分支' }}
      </span>
    </div>

    <!-- 横向泳道：与设计态同构 -->
    <div v-if="lane" class="px-2 py-2">
      <div class="branch-lanes overflow-x-auto">
        <div
          class="relative flex w-max items-stretch gap-4 pt-3 pb-3"
          :style="{ '--lane-count': step.branches.length }"
          data-preview-lane-layout="true"
        >
          <span class="branch-bus branch-bus--top" aria-hidden="true" />
          <div
            v-for="(branch, index) in step.branches"
            :key="branch.id"
            class="branch-lane relative w-[280px] shrink-0"
          >
            <div
              class="border-border/70 bg-card flex h-full min-h-[140px] flex-col rounded-md border"
            >
              <div class="flex flex-col gap-1 px-2 py-1.5">
                <div class="flex items-center gap-2">
                  <span class="min-w-0 truncate text-xs font-medium">
                    {{ branchLabel(branch, index) }}
                  </span>
                  <div class="flex-1" />
                  <Tag v-if="branchHit(branch)" color="green" class="!m-0">
                    已执行
                  </Tag>
                </div>
                <span
                  class="text-muted-foreground min-w-0 flex-1 truncate text-xs"
                >
                  {{ branchSummary(branch) }}
                </span>
              </div>
              <div
                class="border-border/70 min-h-[92px] flex-1 border-t px-2 py-2"
              >
                <slot name="branch" :branch="branch" :branch-index="index" />
              </div>
            </div>
          </div>
          <span class="branch-bus branch-bus--bottom" aria-hidden="true" />
        </div>
      </div>
    </div>

    <!-- 纵向：窄屏或嵌套分支 -->
    <div v-else class="flex flex-col gap-2 px-2 py-2">
      <div
        v-for="(branch, index) in step.branches"
        :key="branch.id"
        class="border-border/70 rounded-md border"
      >
        <div class="flex items-center gap-2 px-2 py-1.5">
          <span class="text-xs font-medium">
            {{ branchLabel(branch, index) }}
          </span>
          <span class="text-muted-foreground min-w-0 flex-1 truncate text-xs">
            {{ branchSummary(branch) }}
          </span>
          <Tag v-if="branchHit(branch)" color="green" class="!m-0">已执行</Tag>
        </div>
        <div class="border-border/70 border-t px-2 py-2">
          <slot name="branch" :branch="branch" :branch-index="index" />
        </div>
      </div>
    </div>
  </div>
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
