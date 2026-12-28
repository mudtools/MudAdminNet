<script lang="ts" setup>
import type {
  AiWorkflowEdge,
  AiWorkflowNode,
  AiWorkflowVariable,
} from '@mud/contracts/ai';

import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed, nextTick, ref } from 'vue';
import { useI18n } from 'vue-i18n';

import { Select } from 'antdv-next';

import {
  buildVariableCandidateGroups,
  insertAtCursor,
} from './param-variable-options';

defineOptions({ name: 'ParamTemplateInput' });

const props = withDefaults(
  defineProps<{
    edges?: AiWorkflowEdge[];
    meta: WorkflowParamMeta;
    nodeId?: string;
    nodes?: AiWorkflowNode[];
    params: Record<string, unknown>;
    variables?: null | Record<string, AiWorkflowVariable>;
  }>(),
  { nodeId: '', nodes: () => [], edges: () => [], variables: null },
);

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const { t } = useI18n();
const textareaRef = ref<HTMLTextAreaElement>();
const picked = ref<null | string>(null);

const text = computed(() => {
  const raw = props.params[props.meta.key];
  return typeof raw === 'string' ? raw : '';
});

const groups = computed(() =>
  buildVariableCandidateGroups({
    nodeId: props.nodeId,
    nodes: props.nodes,
    edges: props.edges,
    variables: props.variables,
    inputMap: props.params.inputMap,
  }),
);

const selectOptions = computed(() =>
  groups.value
    .filter((group) => group.items.length > 0)
    .map((group) => ({
      label: group.labelKey ? t(group.labelKey) : group.label,
      options: group.items.map((item) => ({
        label: item.descriptionKey
          ? `${item.label} · ${t(item.descriptionKey)}`
          : item.label,
        value: item.insert,
      })),
    })),
);

function insertVariable(insert: string) {
  const el = textareaRef.value;
  const result = insertAtCursor(
    text.value,
    insert,
    el?.selectionStart,
    el?.selectionEnd,
  );
  emit('update:modelValue', result.value);
  picked.value = null;
  void nextTick(() => {
    if (el) {
      el.focus();
      el.setSelectionRange(result.cursor, result.cursor);
    }
  });
}

function onPick(value: unknown) {
  if (typeof value === 'string' && value) {
    insertVariable(value);
  }
}
</script>

<template>
  <div>
    <div class="mb-1 flex justify-end">
      <Select
        :value="picked"
        size="small"
        style="width: 190px"
        show-search
        option-filter-prop="label"
        :options="selectOptions"
        :placeholder="t('pages.ai.agent.paramInsertVariable')"
        @update:value="onPick"
      />
    </div>
    <textarea
      ref="textareaRef"
      class="border-border bg-background w-full rounded-md border px-3 py-2 text-xs"
      :rows="meta.rows ?? 3"
      :value="text"
      @input="
        emit('update:modelValue', ($event.target as HTMLTextAreaElement).value)
      "
    />
  </div>
</template>
