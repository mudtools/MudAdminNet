<script setup lang="ts">
import type { ApprovalStep } from '../model/types';

import { computed, nextTick, ref } from 'vue';

import {
  ArrowRightOutlined,
  ExclamationCircleFilled,
  HolderOutlined,
  UserOutlined,
} from '@antdv-next/icons';
import { Input, Tooltip } from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';
import { approvalStepSummary } from '../model/summary';
import NodeActions from './NodeActions.vue';

defineOptions({ name: 'ApprovalCard' });

const props = defineProps<{
  index: number;
  length: number;
  parentId: string;
  step: ApprovalStep;
}>();

const editor = useFlowEditor();
const editing = ref(false);
const draft = ref('');
const inputRef = ref<any>();

const selected = computed(
  () =>
    editor.selection.value.type === 'step' &&
    editor.selection.value.id === props.step.id,
);
const summary = computed(() =>
  approvalStepSummary(props.step, editor.nameMap.value),
);
const errors = computed(() => editor.errors.value.get(props.step.id) ?? []);

function handleSelect() {
  editor.select({ type: 'step', id: props.step.id });
}

function startEdit() {
  if (editor.disabled) return;
  editing.value = true;
  draft.value = props.step.name;
  nextTick(() => inputRef.value?.focus?.());
}

function commitEdit() {
  if (!editing.value) return;
  editing.value = false;
  const name = draft.value.trim();
  if (name && name !== props.step.name) {
    editor.rename(props.step.id, name);
  }
}

function cancelEdit() {
  editing.value = false;
}

function handleAction(action: 'down' | 'duplicate' | 'remove' | 'up') {
  if (editor.disabled) return;
  if (action === 'remove') editor.remove(props.step.id);
  else if (action === 'duplicate') editor.duplicate(props.step.id);
  else if (action === 'up')
    editor.move(props.parentId, props.index, props.index - 1);
  else editor.move(props.parentId, props.index, props.index + 1);
}
</script>

<template>
  <div
    class="bg-card group relative flex min-h-[64px] cursor-pointer items-center gap-2 rounded-lg border px-3 py-2 transition-all duration-150"
    :class="[
      selected
        ? 'border-primary ring-primary/20 ring-2'
        : 'border-border hover:shadow-sm',
    ]"
    :data-step-id="step.id"
    role="button"
    tabindex="0"
    @click="handleSelect"
    @keydown.enter="handleSelect"
  >
    <span
      class="drag-handle text-muted-foreground cursor-grab opacity-0 transition group-hover:opacity-60"
      aria-hidden="true"
    >
      <HolderOutlined />
    </span>
    <span
      class="text-primary bg-primary/10 flex size-8 shrink-0 items-center justify-center rounded-full"
    >
      <UserOutlined />
    </span>
    <div class="min-w-0 flex-1">
      <div v-if="editing" @click.stop>
        <Input
          ref="inputRef"
          v-model:value="draft"
          size="small"
          @blur="commitEdit"
          @keydown.enter="commitEdit"
          @keydown.esc="cancelEdit"
        />
      </div>
      <div
        v-else
        class="truncate text-sm font-medium"
        @dblclick.stop="startEdit"
      >
        {{ step.name || '未命名节点' }}
      </div>
      <div class="text-muted-foreground truncate text-xs">{{ summary }}</div>
    </div>
    <Tooltip v-if="errors.length > 0" :title="errors.join('；')">
      <ExclamationCircleFilled class="shrink-0 text-red-500" />
    </Tooltip>
    <NodeActions
      :can-down="index < length - 1"
      :can-up="index > 0"
      :disabled="editor.disabled"
      @duplicate="handleAction('duplicate')"
      @down="handleAction('down')"
      @remove="handleAction('remove')"
      @up="handleAction('up')"
    />
    <ArrowRightOutlined class="text-muted-foreground shrink-0 text-xs" />
  </div>
</template>
