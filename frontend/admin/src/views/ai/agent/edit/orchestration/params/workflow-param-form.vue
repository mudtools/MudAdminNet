<script lang="ts" setup>
import type {
  AiWorkflowEdge,
  AiWorkflowNode,
  AiWorkflowVariable,
} from '@mud/contracts/ai';

import type {
  WorkflowParamGroup,
  WorkflowParamMeta,
} from '../../../composables/workflow-param-schema';

import { computed, nextTick, onBeforeUnmount, ref } from 'vue';

import { Collapse, CollapsePanel } from 'antdv-next';

import { useAgentDraftContext } from '../../../composables/agent-draft-context';
import {
  readWorkflowParamMetas,
  workflowParamDefaults,
} from '../../../composables/workflow-param-schema';
import ParamFieldRenderer from './param-field-renderer.vue';

defineOptions({ name: 'WorkflowParamForm' });

const props = withDefaults(
  defineProps<{
    edges?: AiWorkflowEdge[];
    modelValue?: null | Record<string, unknown>;
    nodeId?: string;
    nodes?: AiWorkflowNode[];
    schema?: null | Record<string, unknown>;
    variables?: null | Record<string, AiWorkflowVariable>;
  }>(),
  {
    schema: null,
    modelValue: null,
    nodeId: '',
    nodes: () => [],
    edges: () => [],
    variables: null,
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: Record<string, unknown>];
}>();

const { t } = useAgentDraftContext();

const GROUP_DEFS: Array<{ key: WorkflowParamGroup; labelKey: string }> = [
  { key: 'basic', labelKey: 'pages.ai.agent.paramGroupBasic' },
  { key: 'sampling', labelKey: 'pages.ai.agent.paramGroupSampling' },
  { key: 'io', labelKey: 'pages.ai.agent.paramGroupIo' },
  { key: 'retry', labelKey: 'pages.ai.agent.paramGroupRetry' },
];

const rootRef = ref<HTMLElement>();
const activeKeys = ref<string[]>(['basic']);
const highlightedKey = ref('');
let highlightTimer: ReturnType<typeof setTimeout> | undefined;

const metas = computed(() => readWorkflowParamMetas(props.schema));
const defaults = computed(() => workflowParamDefaults(metas.value));
const current = computed(() => props.modelValue ?? {});

const ungrouped = computed(() => metas.value.filter((meta) => !meta.group));
const grouped = computed(() =>
  GROUP_DEFS.map((group) => ({
    ...group,
    items: metas.value.filter((meta) => meta.group === group.key),
  })).filter((group) => group.items.length > 0),
);

function updateParam(key: string, value: unknown) {
  const next: Record<string, unknown> = { ...current.value };
  if (value === undefined) {
    delete next[key];
  } else {
    next[key] = value;
  }
  emit('update:modelValue', next);
}

function escapeSelector(value: string) {
  return globalThis.CSS?.escape
    ? globalThis.CSS.escape(value)
    : value.replaceAll('"', '');
}

async function focusParam(key: string): Promise<boolean> {
  const meta: undefined | WorkflowParamMeta = metas.value.find(
    (item) => item.key === key,
  );
  if (!meta) {
    return false;
  }
  if (meta.group && !activeKeys.value.includes(meta.group)) {
    activeKeys.value = [...activeKeys.value, meta.group];
  }
  await nextTick();
  await nextTick();
  const target = rootRef.value?.querySelector(
    `[data-param-key="${escapeSelector(key)}"]`,
  ) as HTMLElement | null;
  if (!target) {
    return false;
  }
  target.scrollIntoView?.({ behavior: 'smooth', block: 'center' });
  highlightedKey.value = key;
  if (highlightTimer) {
    clearTimeout(highlightTimer);
  }
  highlightTimer = setTimeout(() => {
    highlightedKey.value = '';
  }, 1500);
  return true;
}

onBeforeUnmount(() => {
  if (highlightTimer) {
    clearTimeout(highlightTimer);
  }
});

defineExpose({ focusParam });
</script>

<template>
  <div ref="rootRef">
    <div
      v-if="metas.length === 0"
      class="bg-muted/40 text-muted-foreground rounded-md px-3 py-2 text-xs"
    >
      {{ t('pages.ai.agent.nodeParamsEmpty') }}
    </div>
    <template v-else>
      <div
        v-for="meta in ungrouped"
        :key="meta.key"
        :data-param-key="meta.key"
        class="mb-2 rounded-md transition-shadow"
        :class="{ 'ring-primary ring-2': highlightedKey === meta.key }"
      >
        <ParamFieldRenderer
          :meta="meta"
          :params="current"
          :defaults="defaults"
          :node-id="nodeId"
          :nodes="nodes"
          :edges="edges"
          :variables="variables"
          @update:model-value="updateParam(meta.key, $event)"
        />
      </div>

      <Collapse v-model:active-key="activeKeys" ghost class="mb-2">
        <CollapsePanel
          v-for="group in grouped"
          :key="group.key"
          :header="t(group.labelKey)"
        >
          <div
            v-for="meta in group.items"
            :key="meta.key"
            :data-param-key="meta.key"
            class="mb-2 rounded-md transition-shadow"
            :class="{ 'ring-primary ring-2': highlightedKey === meta.key }"
          >
            <ParamFieldRenderer
              :meta="meta"
              :params="current"
              :defaults="defaults"
              :node-id="nodeId"
              :nodes="nodes"
              :edges="edges"
              :variables="variables"
              @update:model-value="updateParam(meta.key, $event)"
            />
          </div>
        </CollapsePanel>
      </Collapse>
    </template>
  </div>
</template>
