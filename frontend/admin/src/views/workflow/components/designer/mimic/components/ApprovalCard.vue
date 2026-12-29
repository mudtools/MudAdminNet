<script setup lang="ts">
import type { ApprovalStep } from '@mud/workflow/core';

import { computed, nextTick, ref } from 'vue';

import { useI18n } from '@mud/ui/locales';
import {
  approvalStepSummary,
  collaborativeWayLabel,
  nodeKindLabel,
  nodeKindSummary,
  permissionSummary,
} from '@mud/workflow/core';
import { Input, Modal } from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';
import NodeActions from './NodeActions.vue';
import NodeCardShell from './NodeCardShell.vue';

defineOptions({ name: 'ApprovalCard' });

const props = defineProps<{
  index: number;
  length: number;
  parentId: string;
  step: ApprovalStep;
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const editor = useFlowEditor();
const editing = ref(false);
const draft = ref('');
const inputRef = ref<any>();

const selected = computed(
  () =>
    editor.selection.value.type === 'step' &&
    editor.selection.value.id === props.step.id,
);
const flags = computed(() => (props.step.permissionFlag ?? []).filter(Boolean));
const hasFlags = computed(() => flags.value.length > 0);
const kind = computed(() => props.step.nodeKind ?? 'approval');
const emptyText = computed(() => {
  if (editor.disabled) {
    return kind.value === 'cc'
      ? t('pages.workflow.mimic.approvalCard.unsetCc')
      : kind.value === 'recipient'
        ? t('pages.workflow.mimic.approvalCard.unsetRecipient')
        : t('pages.workflow.mimic.approvalCard.unsetApprover');
  }
  return kind.value === 'cc'
    ? t('pages.workflow.mimic.approvalCard.pickCc')
    : kind.value === 'recipient'
      ? t('pages.workflow.mimic.approvalCard.pickRecipient')
      : t('pages.workflow.mimic.approvalCard.pickApprover');
});
const summary = computed(() =>
  approvalStepSummary(props.step, editor.nameMap.value),
);
const personSummary = computed(() =>
  permissionSummary(flags.value, editor.nameMap.value),
);
const badge = computed(() => {
  if (kind.value === 'automation') return nodeKindSummary(props.step);
  if (kind.value === 'subProcess') return '';
  if (!hasFlags.value)
    return t('pages.workflow.mimic.approvalCard.unconfigured');
  if (kind.value === 'cc' || kind.value === 'recipient')
    return t('pages.workflow.mimic.approvalCard.peopleCount', {
      count: flags.value.length,
    });
  return t('pages.workflow.mimic.approvalCard.peopleWithWay', {
    way: collaborativeWayLabel(props.step.collaborativeWay),
    count: flags.value.length,
  });
});
const errors = computed(() => editor.errors.value.get(props.step.id) ?? []);
const errorText = computed(() => errors.value.join('；'));

function handleSelect() {
  editor.select({ type: 'step', id: props.step.id });
  editor.openPanelOnSelect?.();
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

function handleEmpty() {
  if (editor.disabled) return;
  editor.select({ type: 'step', id: props.step.id });
  if (kind.value === 'automation') {
    editor.openPanel?.();
    return;
  }
  if (editor.openHandlerPicker) {
    editor.openHandlerPicker(props.step.id);
  } else {
    editor.openPanel?.();
  }
}

function handleRemove() {
  if (editor.disabled) return;
  Modal.confirm({
    title: t('pages.workflow.mimic.approvalCard.deleteTitle'),
    content: t('pages.workflow.mimic.approvalCard.deleteContent', {
      name:
        props.step.name || t('pages.workflow.mimic.approvalCard.unnamedNode'),
    }),
    okText: t('pages.common.delete'),
    okType: 'danger',
    cancelText: t('pages.common.cancel'),
    onOk: () => editor.remove(props.step.id),
  });
}

function handleAction(action: 'down' | 'duplicate' | 'remove' | 'up') {
  if (editor.disabled) return;
  if (action === 'remove') handleRemove();
  else if (action === 'duplicate') editor.duplicate(props.step.id);
  else if (action === 'up')
    editor.move(props.parentId, props.index, props.index - 1);
  else editor.move(props.parentId, props.index, props.index + 1);
}
</script>

<template>
  <NodeCardShell
    :tone="kind"
    :title="nodeKindLabel(kind)"
    :badge="badge"
    :error="errorText"
    :selected="selected"
    :disabled="editor.disabled"
    :data-id="step.id"
    show-handle
    removable
    @remove="handleRemove"
    @select="handleSelect"
  >
    <template #actions>
      <NodeActions
        :can-down="index < length - 1"
        :can-up="index > 0"
        :disabled="editor.disabled"
        @duplicate="handleAction('duplicate')"
        @down="handleAction('down')"
        @remove="handleAction('remove')"
        @up="handleAction('up')"
      />
    </template>
    <div class="flex items-center gap-2">
      <span
        class="flex size-7 shrink-0 items-center justify-center rounded-full bg-amber-500/10 text-xs text-amber-600"
        aria-hidden="true"
      >
        {{ index + 1 }}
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
          {{ step.name || $t('pages.workflow.mimic.approvalCard.unnamedNode') }}
        </div>
        <div
          v-if="kind === 'automation' || kind === 'subProcess'"
          class="text-muted-foreground truncate text-xs"
        >
          {{ nodeKindSummary(step) }}
        </div>
        <template v-else>
          <div v-if="hasFlags" class="text-muted-foreground truncate text-xs">
            {{ personSummary }}
          </div>
          <button
            v-else
            type="button"
            class="text-primary mt-0.5 inline-flex items-center gap-1 text-xs hover:underline disabled:cursor-default"
            :disabled="editor.disabled"
            @click.stop="handleEmpty"
          >
            {{ emptyText }}
          </button>
          <div
            v-if="hasFlags && step.collaborativeWay === 'vote'"
            class="text-muted-foreground truncate text-xs"
          >
            {{ summary }}
          </div>
        </template>
      </div>
    </div>
  </NodeCardShell>
</template>
