<script setup lang="ts">
import type { InsertKind } from '../model/types';

import { ref } from 'vue';

import { PlusOutlined } from '@antdv-next/icons';
import { Popover } from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';
import AddStepPopover from './AddStepPopover.vue';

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

function handleSelect(kind: InsertKind) {
  editor.insert(props.parentId, props.index, kind);
  open.value = false;
}
</script>

<template>
  <div
    class="group relative flex items-center justify-center"
    :class="compact ? 'h-10' : 'h-7'"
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
        aria-label="插入节点"
        class="bg-card text-muted-foreground hover:border-primary hover:text-primary relative z-10 flex size-6 items-center justify-center rounded-full border border-dashed opacity-70 transition hover:opacity-100 disabled:cursor-not-allowed disabled:opacity-30"
        :disabled="editor.disabled"
      >
        <PlusOutlined class="text-xs" />
      </button>
      <template #content>
        <AddStepPopover
          :allow-parallel-branch="allowParallelBranch"
          :disabled="editor.disabled"
          @select="handleSelect"
        />
      </template>
    </Popover>
  </div>
</template>
