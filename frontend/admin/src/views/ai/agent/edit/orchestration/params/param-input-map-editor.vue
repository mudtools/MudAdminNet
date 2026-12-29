<script lang="ts" setup>
import type { AiWorkflowEdge, AiWorkflowNode } from '@mud/contracts/ai';

import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';

import { DeleteOutlined } from '@antdv-next/icons';
import { Input, Select, Tooltip } from 'antdv-next';

import { isValidInputAlias } from './param-variable-options';

defineOptions({ name: 'ParamInputMapEditor' });

const props = withDefaults(
  defineProps<{
    edges?: AiWorkflowEdge[];
    meta: WorkflowParamMeta;
    nodeId?: string;
    nodes?: AiWorkflowNode[];
    params: Record<string, unknown>;
  }>(),
  { nodeId: '', nodes: () => [], edges: () => [] },
);

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const { t } = useI18n();

interface MapRow {
  id: number;
  alias: string;
  upstream: string;
}

let nextRowId = 1;
const rows = ref<MapRow[]>([]);
let lastEmitted = '__init__';

function sourceJson() {
  return JSON.stringify(props.params[props.meta.key] ?? null);
}

function resetRows() {
  const raw = props.params[props.meta.key];
  const entries =
    raw && typeof raw === 'object' && !Array.isArray(raw)
      ? Object.entries(raw as Record<string, unknown>)
      : [];
  rows.value = entries.map(([alias, upstream]) => ({
    id: nextRowId++,
    alias,
    upstream: typeof upstream === 'string' ? upstream : '',
  }));
}

watch(
  sourceJson,
  (json) => {
    if (json !== lastEmitted) {
      resetRows();
      lastEmitted = json;
    }
  },
  { immediate: true },
);

const upstreamOptions = computed(() => {
  const ids = [
    ...new Set(
      props.edges
        .filter((edge) => edge.to === props.nodeId)
        .map((edge) => edge.from),
    ),
  ];
  return ids.map((id) => {
    const node = props.nodes.find((item) => item.nodeId === id);
    const display = node ? node.displayName || node.name || node.nodeId : id;
    return { label: `${display}（${id}）`, value: id };
  });
});

function aliasError(row: MapRow) {
  if (!row.alias.trim()) {
    return '';
  }
  if (!isValidInputAlias(row.alias)) {
    return t('pages.ai.agent.paramAliasInvalid');
  }
  if (rows.value.filter((item) => item.alias === row.alias).length > 1) {
    return t('pages.ai.agent.paramAliasDuplicate');
  }
  return '';
}

const upstreamError = computed(() =>
  rows.value.some((row) => row.alias.trim() && !row.upstream)
    ? t('pages.ai.agent.paramUpstreamRequired')
    : '',
);

function commit() {
  const next: Record<string, string> = {};
  for (const row of rows.value) {
    if (
      isValidInputAlias(row.alias) &&
      row.upstream &&
      aliasError(row) === ''
    ) {
      next[row.alias] = row.upstream;
    }
  }
  const payload = Object.keys(next).length > 0 ? next : undefined;
  lastEmitted = JSON.stringify(payload ?? null);
  emit('update:modelValue', payload);
}

function addRow() {
  rows.value = [...rows.value, { id: nextRowId++, alias: '', upstream: '' }];
}

function removeRow(id: number) {
  rows.value = rows.value.filter((row) => row.id !== id);
  commit();
}
</script>

<template>
  <div class="space-y-2">
    <div v-if="rows.length === 0" class="text-muted-foreground text-xs">
      {{ t('pages.ai.agent.paramInputMapEmpty') }}
    </div>
    <div v-for="row in rows" :key="row.id" class="space-y-1">
      <div
        class="grid grid-cols-[minmax(0,1fr)_minmax(0,1fr)_auto] items-center gap-2"
      >
        <Input
          :value="row.alias"
          class="min-w-0"
          size="small"
          :placeholder="t('pages.ai.agent.paramAliasPlaceholder')"
          :status="aliasError(row) ? 'error' : undefined"
          @update:value="
            (v: string) => {
              row.alias = v;
              commit();
            }
          "
        />
        <Select
          :value="row.upstream || undefined"
          class="min-w-0"
          size="small"
          show-search
          option-filter-prop="label"
          :options="upstreamOptions"
          :placeholder="t('pages.ai.agent.paramUpstreamPlaceholder')"
          @update:value="
            (v: unknown) => {
              row.upstream = v ? String(v) : '';
              commit();
            }
          "
        />
        <Tooltip :title="t('pages.ai.agent.paramRemoveRow')">
          <a-button
            size="small"
            type="text"
            danger
            class="!px-1.5"
            @click="removeRow(row.id)"
          >
            <DeleteOutlined />
          </a-button>
        </Tooltip>
      </div>
      <div v-if="aliasError(row)" class="text-xs text-red-500">
        {{ aliasError(row) }}
      </div>
    </div>
    <div v-if="upstreamError" class="text-xs text-red-500">
      {{ upstreamError }}
    </div>
    <a-button size="small" block @click="addRow">
      {{ t('pages.ai.agent.paramAddMapping') }}
    </a-button>
  </div>
</template>
