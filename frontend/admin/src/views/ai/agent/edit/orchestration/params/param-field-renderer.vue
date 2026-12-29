<script lang="ts" setup>
import type {
  AiWorkflowEdge,
  AiWorkflowNode,
  AiWorkflowVariable,
} from '@mud/contracts/ai';

import type { Component } from 'vue';

import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed } from 'vue';

import { QuestionCircleOutlined } from '@antdv-next/icons';
import { Switch, Tooltip } from 'antdv-next';

import { useAgentDraftContext } from '../../../composables/agent-draft-context';
import {
  buildWorkflowParamHint,
  isParamVisible,
} from '../../../composables/workflow-param-schema';
import ParamAssetSelect from './param-asset-select.vue';
import ParamAssignmentsEditor from './param-assignments-editor.vue';
import ParamFormFieldSelect from './param-form-field-select.vue';
import ParamInputMapEditor from './param-input-map-editor.vue';
import ParamJsonSchemaEditor from './param-json-schema-editor.vue';
import ParamJsonText from './param-json-text.vue';
import ParamKnowledgeSelect from './param-knowledge-select.vue';
import ParamModelSelect from './param-model-select.vue';
import ParamPrimitiveField from './param-primitive-field.vue';
import ParamRetryPolicyEditor from './param-retry-policy-editor.vue';
import ParamTemplateInput from './param-template-input.vue';
import ParamToolSelect from './param-tool-select.vue';

defineOptions({ name: 'ParamFieldRenderer' });

const props = withDefaults(
  defineProps<{
    defaults?: Record<string, unknown>;
    edges?: AiWorkflowEdge[];
    meta: WorkflowParamMeta;
    nodeId?: string;
    nodes?: AiWorkflowNode[];
    params: Record<string, unknown>;
    variables?: null | Record<string, AiWorkflowVariable>;
  }>(),
  {
    defaults: () => ({}),
    nodeId: '',
    nodes: () => [],
    edges: () => [],
    variables: null,
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const { t } = useAgentDraftContext();

interface WidgetEntry {
  component: Component;
  /** 自绘 label 行的复合编辑器（模板输入 / 重试策略），需要 hint 自行渲染 */
  ownLabel?: boolean;
}

const WIDGET_COMPONENTS: Record<string, WidgetEntry> = {
  select: { component: ParamPrimitiveField },
  'radio-group': { component: ParamPrimitiveField },
  'code-textarea': { component: ParamPrimitiveField },
  'model-select': { component: ParamModelSelect },
  'tool-select': { component: ParamToolSelect },
  'sub-agent-select': { component: ParamAssetSelect },
  'mcp-select': { component: ParamAssetSelect },
  'knowledge-select': { component: ParamKnowledgeSelect },
  'variable-textarea': { component: ParamTemplateInput, ownLabel: true },
  'input-map-editor': { component: ParamInputMapEditor },
  'json-schema-editor': { component: ParamJsonSchemaEditor },
  'json-text': { component: ParamJsonText },
  'form-field-select': { component: ParamFormFieldSelect },
  'assignments-editor': { component: ParamAssignmentsEditor },
  'retry-policy': { component: ParamRetryPolicyEditor, ownLabel: true },
};

const widgetEntry = computed(
  () => WIDGET_COMPONENTS[props.meta.widget ?? ''],
);

const activeComponent = computed<Component>(
  () => widgetEntry.value?.component ?? ParamPrimitiveField,
);

const ownLabel = computed(
  () => widgetEntry.value?.ownLabel === true,
);

const visible = computed(() =>
  isParamVisible(props.meta, props.params, props.defaults),
);

const label = computed(
  () =>
    `${props.meta.title || props.meta.key}${props.meta.required ? ' *' : ''}`,
);

const hint = computed(() => buildWorkflowParamHint(props.meta, t));

const isBooleanField = computed(() => props.meta.kind === 'boolean');

const showClear = computed(
  () =>
    !props.meta.required &&
    props.params[props.meta.key] !== undefined &&
    visible.value,
);
</script>

<template>
  <div v-if="visible">
    <div v-if="isBooleanField" class="flex items-center gap-1 py-0.5">
      <span class="min-w-0 flex-1 truncate text-xs">{{ label }}</span>
      <Tooltip v-if="hint">
        <template #title>{{ hint }}</template>
        <QuestionCircleOutlined
          class="text-muted-foreground shrink-0 text-[11px]"
        />
      </Tooltip>
      <Switch
        size="small"
        :checked="Boolean(params[meta.key])"
        @update:checked="emit('update:modelValue', $event)"
      />
    </div>
    <template v-else-if="ownLabel">
      <component
        :is="activeComponent"
        :hint="hint"
        :meta="meta"
        :params="params"
        :node-id="nodeId"
        :nodes="nodes"
        :edges="edges"
        :variables="variables"
        @update:model-value="emit('update:modelValue', $event)"
      />
    </template>
    <template v-else>
      <div class="mb-1 flex items-center gap-1">
        <span class="min-w-0 flex-1 truncate text-xs">{{ label }}</span>
        <Tooltip v-if="hint">
          <template #title>{{ hint }}</template>
          <QuestionCircleOutlined
            class="text-muted-foreground shrink-0 text-[11px]"
          />
        </Tooltip>
      </div>
      <component
        :is="activeComponent"
        :meta="meta"
        :params="params"
        :node-id="nodeId"
        :nodes="nodes"
        :edges="edges"
        :variables="variables"
        @update:model-value="emit('update:modelValue', $event)"
      />
    </template>
    <div v-if="showClear" class="mt-1 flex justify-end">
      <a-button
        size="small"
        type="link"
        @click="emit('update:modelValue', undefined)"
      >
        {{ t('pages.ai.agent.paramClear') }}
      </a-button>
    </div>
  </div>
</template>
