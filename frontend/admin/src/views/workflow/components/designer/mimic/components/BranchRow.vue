<script setup lang="ts">
import type { Branch } from '../model/types';

import { computed, ref } from 'vue';

import {
  DeleteOutlined,
  DownOutlined,
  ExclamationCircleFilled,
  RightOutlined,
  UpOutlined,
} from '@antdv-next/icons';
import { Button, Modal, Tooltip } from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';
import { conditionSummary } from '../model/condition';
import { firstBranchError } from '../model/issues';

defineOptions({ name: 'BranchRow' });

const props = withDefaults(
  defineProps<{
    branch: Branch;
    /** 所属块为规则集时按规则语义展示 */
    decision?: boolean;
    index: number;
    length: number;
    /** lane：横向泳道列；row：纵向优先级行 */
    mode?: 'lane' | 'row';
    nextDefault?: boolean;
  }>(),
  { decision: false, mode: 'row', nextDefault: false },
);

const editor = useFlowEditor();
const expanded = ref(true);

const selected = computed(() => {
  const selection = editor.selection.value;
  return (
    selection.type === 'condition' && selection.branchId === props.branch.id
  );
});

const isParallel = computed(() => props.branch.condition === undefined);
const isDefault = computed(
  () => props.branch.condition !== undefined && !props.branch.condition.trim(),
);
const title = computed(() => {
  if (props.decision) {
    return isDefault.value ? 'else 规则' : `规则${props.index + 1}`;
  }
  if (isParallel.value) return `分支${props.index + 1}`;
  if (isDefault.value) return '默认条件';
  return `条件${props.index + 1}`;
});
const summary = computed(() => {
  if (props.decision && isDefault.value) return '未命中任何规则时进入此分支';
  if (isParallel.value) return '所有分支同时执行';
  if (isDefault.value) return '其他条件进入此分支';
  const text = conditionSummary(props.branch.condition);
  const count = (props.branch.assignments ?? []).length;
  return count > 0 ? `${text} · 赋值 ${count} 项` : text;
});
const error = computed(() =>
  firstBranchError(editor.issues.value, props.branch.id),
);
const canUp = computed(
  () => !editor.disabled && !isDefault.value && props.index > 0,
);
const canDown = computed(
  () =>
    !editor.disabled &&
    !isDefault.value &&
    props.index < props.length - 1 &&
    !props.nextDefault,
);

function handleSelect() {
  editor.select({
    type: 'condition',
    branchId: props.branch.id,
    branchIndex: props.index,
  });
}

function handleRemove() {
  if (editor.disabled) return;
  if (isDefault.value) {
    Modal.confirm({
      title: props.decision ? '删除 else 规则' : '删除默认条件',
      content: props.decision
        ? '删除后规则全部未命中时将无兜底分支，确认删除？'
        : '删除后未命中任何条件时将无分支可走，确认删除？',
      okText: '删除',
      okType: 'danger',
      cancelText: '取消',
      onOk: () => editor.removeCondition(props.branch.id),
    });
    return;
  }
  editor.removeCondition(props.branch.id);
}

function handleMove(delta: number) {
  if (editor.disabled) return;
  editor.moveBranch(props.branch.id, delta);
}
</script>

<template>
  <div
    class="rounded-md border transition-colors"
    :class="[
      isDefault
        ? 'border-border/60 bg-muted/40 border-dashed'
        : 'border-border/70',
      selected ? 'ring-primary/30 ring-1' : '',
      mode === 'lane' ? 'flex h-full min-h-[140px] flex-col' : '',
    ]"
  >
    <!-- 横向泳道列头：两行紧凑布局，避免 280px 宽度内操作按钮溢出 -->
    <div
      v-if="mode === 'lane'"
      class="flex cursor-pointer flex-col gap-1 rounded-t-md px-2 py-1.5"
      :class="[selected ? 'bg-primary/5' : 'hover:bg-muted/40']"
      role="button"
      tabindex="0"
      @click="handleSelect"
      @keydown.enter="handleSelect"
    >
      <div class="flex items-center gap-1">
        <Button
          type="text"
          size="small"
          class="!size-5 !p-0"
          :aria-label="expanded ? '收起分支' : '展开分支'"
          @click.stop="expanded = !expanded"
        >
          <template #icon>
            <DownOutlined v-if="expanded" class="text-xs" />
            <RightOutlined v-else class="text-xs" />
          </template>
        </Button>
        <span class="min-w-0 truncate text-xs font-medium">{{ title }}</span>
        <span
          class="bg-muted text-muted-foreground shrink-0 rounded px-1 text-[11px] leading-4"
        >
          {{ decision ? `匹配${index + 1}` : `优先级${index + 1}` }}
        </span>
        <div class="flex-1" />
        <Tooltip v-if="error" :title="error">
          <ExclamationCircleFilled class="shrink-0 text-red-500" />
        </Tooltip>
      </div>
      <div class="flex items-center gap-1.5">
        <span class="text-muted-foreground min-w-0 flex-1 truncate text-xs">
          {{ summary }}
        </span>
        <span class="text-muted-foreground shrink-0 text-xs">
          {{ branch.steps.length }} 步
        </span>
        <template v-if="!editor.disabled">
          <Tooltip title="前移分支">
            <Button
              type="text"
              size="small"
              class="!size-5 !p-0"
              aria-label="前移分支"
              :disabled="!canUp"
              @click.stop="handleMove(-1)"
            >
              <template #icon><UpOutlined class="text-xs" /></template>
            </Button>
          </Tooltip>
          <Tooltip title="后移分支">
            <Button
              type="text"
              size="small"
              class="!size-5 !p-0"
              aria-label="后移分支"
              :disabled="!canDown"
              @click.stop="handleMove(1)"
            >
              <template #icon><DownOutlined class="text-xs" /></template>
            </Button>
          </Tooltip>
          <Tooltip title="删除分支">
            <Button
              type="text"
              danger
              size="small"
              class="!size-5 !p-0"
              aria-label="删除分支"
              @click.stop="handleRemove"
            >
              <template #icon><DeleteOutlined class="text-xs" /></template>
            </Button>
          </Tooltip>
        </template>
      </div>
    </div>

    <!-- 纵向优先级行头 -->
    <div
      v-else
      class="flex cursor-pointer items-center gap-1.5 rounded-t-md px-2 py-1.5"
      :class="[selected ? 'bg-primary/5' : 'hover:bg-muted/40']"
      role="button"
      tabindex="0"
      @click="handleSelect"
      @keydown.enter="handleSelect"
    >
      <Button
        type="text"
        size="small"
        class="!size-5 !p-0"
        :aria-label="expanded ? '收起分支' : '展开分支'"
        @click.stop="expanded = !expanded"
      >
        <template #icon>
          <DownOutlined v-if="expanded" class="text-xs" />
          <RightOutlined v-else class="text-xs" />
        </template>
      </Button>
      <span class="shrink-0 text-xs font-medium whitespace-nowrap">
        {{ title }}
      </span>
      <span
        class="bg-muted text-muted-foreground shrink-0 rounded px-1 text-[11px] leading-4"
      >
        {{ decision ? `匹配${index + 1}` : `优先级${index + 1}` }}
      </span>
      <span class="text-muted-foreground min-w-0 flex-1 truncate text-xs">
        {{ summary }}
      </span>
      <Tooltip v-if="error" :title="error">
        <ExclamationCircleFilled class="shrink-0 text-red-500" />
      </Tooltip>
      <span class="text-muted-foreground shrink-0 text-xs">
        {{ branch.steps.length }} 步
      </span>
      <template v-if="!editor.disabled">
        <Tooltip title="上移分支">
          <Button
            type="text"
            size="small"
            class="!size-6 !p-0"
            aria-label="上移分支"
            :disabled="!canUp"
            @click.stop="handleMove(-1)"
          >
            <template #icon><UpOutlined class="text-xs" /></template>
          </Button>
        </Tooltip>
        <Tooltip title="下移分支">
          <Button
            type="text"
            size="small"
            class="!size-6 !p-0"
            aria-label="下移分支"
            :disabled="!canDown"
            @click.stop="handleMove(1)"
          >
            <template #icon><DownOutlined class="text-xs" /></template>
          </Button>
        </Tooltip>
        <Tooltip title="删除分支">
          <Button
            type="text"
            danger
            size="small"
            class="!size-6 !p-0"
            aria-label="删除分支"
            @click.stop="handleRemove"
          >
            <template #icon><DeleteOutlined class="text-xs" /></template>
          </Button>
        </Tooltip>
      </template>
    </div>

    <div
      v-show="expanded"
      class="border-border/70 border-t px-2 py-2"
      :class="mode === 'lane' ? 'min-h-[92px] flex-1' : ''"
    >
      <div v-if="error" class="mb-1 text-xs text-red-500">{{ error }}</div>
      <slot />
    </div>
  </div>
</template>
