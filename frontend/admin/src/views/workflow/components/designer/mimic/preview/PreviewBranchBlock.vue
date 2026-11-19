<script setup lang="ts">
import type { PreviewRuntime } from '../composables/use-preview-model';
import type { Branch, BranchStep } from '../model/types';

import { computed } from 'vue';

import { ApartmentOutlined } from '@antdv-next/icons';
import { Tag } from 'antdv-next';

import { branchStatus } from '../composables/use-preview-model';
import { conditionSummary } from '../model/condition';
import { gatewayLabel } from '../model/summary';

defineOptions({ name: 'PreviewBranchBlock' });

const props = withDefaults(
  defineProps<{
    expanded?: boolean;
    runtime?: PreviewRuntime;
    step: BranchStep;
  }>(),
  { expanded: true, runtime: undefined },
);

function branchHit(branch: Branch): boolean {
  if (!props.runtime) return false;
  return branchStatus(branch.steps, props.runtime) > 0;
}

const title = computed(() => gatewayLabel(props.step.gateway));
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
        {{ step.branches.length }} 条分支
      </span>
    </div>
    <div class="flex flex-col gap-2 px-2 py-2">
      <div
        v-for="(branch, index) in step.branches"
        :key="branch.id"
        class="border-border/70 rounded-md border"
      >
        <div class="flex items-center gap-2 px-2 py-1.5">
          <span class="text-xs font-medium">
            {{ branch.name || `分支${index + 1}` }}
          </span>
          <span class="text-muted-foreground min-w-0 flex-1 truncate text-xs">
            {{
              branch.condition === undefined
                ? '并行执行'
                : conditionSummary(branch.condition)
            }}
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
