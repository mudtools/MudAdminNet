<script setup lang="ts">
import type { Branch, BranchStep } from '../model/types';

import { computed } from 'vue';

import { PlusOutlined } from '@antdv-next/icons';
import { Button } from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';
import { gatewayLabel } from '../model/summary';
import BranchRow from './BranchRow.vue';
import NodeCardShell from './NodeCardShell.vue';

defineOptions({ name: 'BranchBlock' });

const props = defineProps<{ step: BranchStep }>();

const editor = useFlowEditor();

const selected = computed(
  () =>
    editor.selection.value.type === 'branch' &&
    editor.selection.value.id === props.step.id,
);
const errors = computed(() => editor.errors.value.get(props.step.id) ?? []);
const errorText = computed(() => errors.value.join('；'));
const isDefaultBranch = (branch?: Branch) =>
  Boolean(branch && branch.condition !== undefined && !branch.condition.trim());
const hasDefault = computed(() =>
  props.step.branches.some((branch) => isDefaultBranch(branch)),
);
const badge = computed(() =>
  props.step.gateway === 'serial'
    ? `${props.step.branches.length} 条条件 · 默认条件${hasDefault.value ? '已设置' : '未设置'}`
    : `${props.step.branches.length} 条分支`,
);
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
  <NodeCardShell
    tone="condition"
    :title="gatewayLabel(step.gateway)"
    :badge="badge"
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
        @click.stop="handleAdd"
      >
        <template #icon><PlusOutlined /></template>
        {{ addLabel }}
      </Button>
    </template>
    <div class="flex flex-col gap-2">
      <div
        v-if="step.gateway === 'serial'"
        class="text-muted-foreground text-xs"
      >
        自上而下匹配，第一个命中生效
      </div>
      <BranchRow
        v-for="(branch, index) in step.branches"
        :key="branch.id"
        :branch="branch"
        :index="index"
        :length="step.branches.length"
        :next-default="isDefaultBranch(step.branches[index + 1])"
      >
        <slot name="branch" v-bind="branchSlotProps(branch, index)" />
      </BranchRow>
      <div
        v-if="step.gateway !== 'serial'"
        class="text-muted-foreground text-xs"
      >
        所有分支将在结束节点汇聚，分支块之后不能再插入步骤
      </div>
    </div>
  </NodeCardShell>
</template>
