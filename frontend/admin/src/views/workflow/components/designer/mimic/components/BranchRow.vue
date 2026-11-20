<script setup lang="ts">
import type { Branch } from '../model/types';

import { computed, ref } from 'vue';

import {
  DeleteOutlined,
  DownOutlined,
  RightOutlined,
  UpOutlined,
} from '@antdv-next/icons';
import { Button, Tooltip } from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';
import { conditionSummary } from '../model/condition';

defineOptions({ name: 'BranchRow' });

const props = defineProps<{ branch: Branch; index: number }>();

const editor = useFlowEditor();
const expanded = ref(true);

const selected = computed(() => {
  const selection = editor.selection.value;
  return (
    selection.type === 'condition' && selection.branchId === props.branch.id
  );
});

const summary = computed(() => {
  if (props.branch.condition === undefined) return '并行执行';
  return conditionSummary(props.branch.condition);
});

function handleSelect() {
  editor.select({
    type: 'condition',
    branchId: props.branch.id,
    branchIndex: props.index,
  });
}

function handleRemove() {
  if (editor.disabled) return;
  editor.removeCondition(props.branch.id);
}

function handleMove(delta: number) {
  if (editor.disabled) return;
  editor.moveBranch(props.branch.id, delta);
}
</script>

<template>
  <div class="border-border/70 rounded-md border">
    <div
      class="flex cursor-pointer items-center gap-2 rounded-t-md px-2 py-1.5"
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
      <span class="text-xs font-medium">{{
        branch.name || `分支${index + 1}`
      }}</span>
      <span class="text-muted-foreground min-w-0 flex-1 truncate text-xs">
        {{ summary }}
      </span>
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
            :disabled="index === 0"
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
    <div v-show="expanded" class="border-border/70 border-t px-2 py-2">
      <slot />
    </div>
  </div>
</template>
