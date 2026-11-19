<script setup lang="ts">
import type { Branch, BranchStep } from '../model/types';

import { computed } from 'vue';

import {
  ApartmentOutlined,
  ExclamationCircleFilled,
  PlusOutlined,
} from '@antdv-next/icons';
import { Button, Tooltip } from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';
import { gatewayLabel } from '../model/summary';
import BranchRow from './BranchRow.vue';

defineOptions({ name: 'BranchBlock' });

const props = defineProps<{ step: BranchStep }>();

const editor = useFlowEditor();

const selected = computed(
  () =>
    editor.selection.value.type === 'branch' &&
    editor.selection.value.id === props.step.id,
);
const errors = computed(() => editor.errors.value.get(props.step.id) ?? []);
const addLabel = computed(() =>
  props.step.gateway === 'serial' ? '添加条件' : '添加分支',
);

function handleSelect() {
  editor.select({ type: 'branch', id: props.step.id });
}

function handleAdd() {
  if (editor.disabled) return;
  editor.addBranch(props.step.id);
}

function branchSlotProps(branch: Branch, index: number) {
  return { branch, branchIndex: index };
}
</script>

<template>
  <div
    class="bg-card rounded-lg border transition-all duration-150"
    :class="[
      selected
        ? 'border-primary ring-primary/20 ring-2'
        : 'border-border hover:shadow-sm',
    ]"
    :data-step-id="step.id"
  >
    <div
      class="flex cursor-pointer items-center gap-2 rounded-t-lg px-3 py-2"
      role="button"
      tabindex="0"
      @click="handleSelect"
      @keydown.enter="handleSelect"
    >
      <span
        class="flex size-8 shrink-0 items-center justify-center rounded-full bg-amber-500/10 text-amber-600"
      >
        <ApartmentOutlined />
      </span>
      <span class="text-sm font-medium">{{ gatewayLabel(step.gateway) }}</span>
      <span class="text-muted-foreground text-xs">
        {{ step.branches.length }} 条分支
      </span>
      <Tooltip v-if="errors.length > 0" :title="errors.join('；')">
        <ExclamationCircleFilled class="text-red-500" />
      </Tooltip>
      <div class="flex-1" />
      <Button
        v-if="!editor.disabled"
        type="text"
        size="small"
        @click.stop="handleAdd"
      >
        <template #icon><PlusOutlined /></template>
        {{ addLabel }}
      </Button>
    </div>
    <div class="flex flex-col gap-2 px-2 pb-2">
      <BranchRow
        v-for="(branch, index) in step.branches"
        :key="branch.id"
        :branch="branch"
        :index="index"
      >
        <slot name="branch" v-bind="branchSlotProps(branch, index)" />
      </BranchRow>
      <div
        v-if="step.gateway !== 'serial'"
        class="text-muted-foreground px-2 text-xs"
      >
        所有分支将在结束节点汇聚，分支块之后不能再插入步骤
      </div>
    </div>
  </div>
</template>
