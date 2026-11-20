<script setup lang="ts">
import type { InsertKind } from '../model/types';

import { computed, ref } from 'vue';

import { PlusOutlined } from '@antdv-next/icons';
import { Popover } from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';
import NodePalette from './NodePalette.vue';

defineOptions({ name: 'InsertLine' });

const props = withDefaults(
  defineProps<{
    allowParallelBranch?: boolean;
    compact?: boolean;
    index: number;
    parentId: string;
  }>(),
  { allowParallelBranch: false, compact: false },
);

const editor = useFlowEditor();
const open = ref(false);

const ariaLabel = computed(() =>
  props.index === 0 ? '在流程开头插入节点' : `在第 ${props.index} 步后插入节点`,
);

function handleSelect(kind: InsertKind) {
  editor.insert(props.parentId, props.index, kind);
  open.value = false;
}
</script>

<template>
  <div
    class="group relative flex items-center justify-center"
    :class="compact ? 'h-10' : 'h-8'"
  >
    <span class="bg-border absolute h-full w-px" />
    <Popover
      :open="open"
      trigger="click"
      placement="right"
      @open-change="(value: boolean) => (open = value)"
    >
      <button
        type="button"
        :aria-label="ariaLabel"
        :aria-expanded="open"
        class="bg-card text-muted-foreground hover:border-primary hover:text-primary relative z-10 flex size-6 items-center justify-center rounded-full border opacity-70 transition hover:scale-110 hover:opacity-100 disabled:cursor-not-allowed disabled:opacity-30"
        :disabled="editor.disabled"
      >
        <PlusOutlined class="text-xs" />
      </button>
      <template #content>
        <NodePalette
          :allow-parallel-branch="allowParallelBranch"
          :disabled="editor.disabled"
          @close="open = false"
          @select="handleSelect"
        />
      </template>
    </Popover>
  </div>
</template>
