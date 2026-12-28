<script lang="ts" setup>
import type {
  AiWorkflowEdge,
  AiWorkflowNode,
  AiWorkflowVariable,
} from '@mud/contracts/ai';

import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed, ref } from 'vue';
import { useI18n } from 'vue-i18n';

import { Input, Select } from 'antdv-next';

import { readSchemaEnumOptions } from '../../../composables/workflow-param-schema';
import { buildVariableCandidateGroups } from './param-variable-options';

defineOptions({ name: 'ParamAssignmentsEditor' });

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
const picked = ref<null | string>(null);

interface AssignmentItem {
  name: string;
  type: string;
  valueTemplate: string;
  [key: string]: unknown;
}

const rows = computed<AssignmentItem[]>(() => {
  const raw = props.params[props.meta.key];
  if (!Array.isArray(raw)) {
    return [];
  }
  return raw
    .filter(
      (item): item is Record<string, unknown> =>
        typeof item === 'object' && item !== null && !Array.isArray(item),
    )
    .map((item) => ({
      ...item,
      name: typeof item.name === 'string' ? item.name : '',
      type: typeof item.type === 'string' ? item.type : 'string',
      valueTemplate:
        typeof item.valueTemplate === 'string' ? item.valueTemplate : '',
    }));
});

const typeSchema = computed(() => {
  const items = props.meta.raw.items;
  if (!items || typeof items !== 'object' || Array.isArray(items)) {
    return undefined;
  }
  const properties = (items as Record<string, unknown>).properties;
  return properties &&
    typeof properties === 'object' &&
    !Array.isArray(properties)
    ? (properties as Record<string, unknown>).type
    : undefined;
});

const typeOptions = computed(() => {
  const fromSchema = readSchemaEnumOptions(typeSchema.value);
  if (fromSchema.length > 0) {
    return fromSchema;
  }
  return ['string', 'number', 'boolean', 'json'].map((value) => ({
    label: value,
    value,
  }));
});

const variableOptions = computed(() =>
  buildVariableCandidateGroups({
    nodeId: props.nodeId,
    nodes: props.nodes,
    edges: props.edges,
    variables: props.variables,
  })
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

function commit(next: AssignmentItem[]) {
  emit('update:modelValue', next);
}

function patchRow(index: number, patch: Partial<AssignmentItem>) {
  commit(
    rows.value.map((row, i) => (i === index ? { ...row, ...patch } : row)),
  );
}

function removeRow(index: number) {
  commit(rows.value.filter((_, i) => i !== index));
}

function addRow() {
  if (
    props.meta.maxItems !== undefined &&
    rows.value.length >= props.meta.maxItems
  ) {
    return;
  }
  commit([...rows.value, { name: '', type: 'string', valueTemplate: '' }]);
}

function insertVariable(index: number, value: unknown) {
  if (typeof value !== 'string' || !value) {
    return;
  }
  const current = rows.value[index]?.valueTemplate ?? '';
  patchRow(index, { valueTemplate: `${current}${value}` });
  picked.value = null;
}
</script>

<template>
  <div class="space-y-2">
    <div
      v-for="(row, index) in rows"
      :key="index"
      class="border-border space-y-1 rounded border p-2"
    >
      <div class="flex items-center gap-2">
        <Input
          :value="row.name"
          size="small"
          :placeholder="t('pages.ai.agent.paramVarNamePlaceholder')"
          @update:value="patchRow(index, { name: String($event) })"
        />
        <Select
          :value="row.type"
          size="small"
          style="width: 110px"
          show-search
          option-filter-prop="label"
          :options="typeOptions"
          @update:value="patchRow(index, { type: String($event) })"
        />
        <a-button size="small" type="link" danger @click="removeRow(index)">
          {{ t('pages.ai.agent.paramRemoveRow') }}
        </a-button>
      </div>
      <div class="flex items-start gap-2">
        <Input
          :value="row.valueTemplate"
          size="small"
          @update:value="patchRow(index, { valueTemplate: String($event) })"
        />
        <Select
          :value="picked"
          size="small"
          style="width: 110px"
          show-search
          option-filter-prop="label"
          :options="variableOptions"
          :placeholder="t('pages.ai.agent.paramInsertShort')"
          @update:value="insertVariable(index, $event)"
        />
      </div>
    </div>
    <a-button size="small" block @click="addRow">
      {{ t('pages.ai.agent.paramAddAssignment') }}
    </a-button>
  </div>
</template>
