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

import { DownOutlined } from '@antdv-next/icons';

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
    issueKeys?: string[];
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
    issueKeys: () => [],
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

function toggleGroup(key: string) {
  activeKeys.value = activeKeys.value.includes(key)
    ? activeKeys.value.filter((item) => item !== key)
    : [...activeKeys.value, key];
}

/** 组内有编译错误时显示红点，折叠状态下也能发现配置问题 */
function groupHasIssue(key: string) {
  return grouped.value
    .find((group) => group.key === key)
    ?.items.some((meta) => props.issueKeys.includes(meta.key));
}

/** 组内任一参数已显式配置时显示配置点 */
function groupConfigured(key: string) {
  return grouped.value
    .find((group) => group.key === key)
    ?.items.some((meta) => current.value[meta.key] !== undefined);
}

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
  <div ref="rootRef" class="space-y-3">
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
        class="rounded-md transition-shadow"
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

      <section
        v-for="group in grouped"
        :key="group.key"
        class="border-border rounded-lg border"
      >
        <button
          type="button"
          class="hover:text-foreground flex w-full cursor-pointer items-center gap-1.5 rounded-lg px-2.5 py-2 text-left text-xs font-medium"
          @click="toggleGroup(group.key)"
        >
          <DownOutlined
            class="text-muted-foreground text-[9px] transition-transform"
            :class="
              activeKeys.includes(group.key) ? '' : '-rotate-90'
            "
          />
          <span class="min-w-0 flex-1 truncate">
            {{ t(group.labelKey) }}
          </span>
          <span
            v-if="groupHasIssue(group.key)"
            class="size-1.5 shrink-0 rounded-full bg-red-500"
          ></span>
          <span
            v-else-if="groupConfigured(group.key)"
            class="bg-primary size-1.5 shrink-0 rounded-full opacity-60"
          ></span>
        </button>
        <div
          v-show="activeKeys.includes(group.key)"
          class="border-border space-y-3 border-t px-2.5 py-3"
        >
          <div
            v-for="meta in group.items"
            :key="meta.key"
            :data-param-key="meta.key"
            class="rounded-md transition-shadow"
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
        </div>
      </section>
    </template>
  </div>
</template>
