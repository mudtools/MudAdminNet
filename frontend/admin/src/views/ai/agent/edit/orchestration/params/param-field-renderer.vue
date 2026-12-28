<script lang="ts" setup>
import type {
  AiWorkflowEdge,
  AiWorkflowNode,
  AiWorkflowVariable,
} from '@mud/contracts/ai';

import type { Component } from 'vue';

import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed } from 'vue';

import { FormItem } from 'antdv-next';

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

const WIDGET_COMPONENTS: Record<string, Component> = {
  select: ParamPrimitiveField,
  'radio-group': ParamPrimitiveField,
  'code-textarea': ParamPrimitiveField,
  'model-select': ParamModelSelect,
  'tool-select': ParamToolSelect,
  'sub-agent-select': ParamAssetSelect,
  'mcp-select': ParamAssetSelect,
  'knowledge-select': ParamKnowledgeSelect,
  'variable-textarea': ParamTemplateInput,
  'input-map-editor': ParamInputMapEditor,
  'json-schema-editor': ParamJsonSchemaEditor,
  'json-text': ParamJsonText,
  'form-field-select': ParamFormFieldSelect,
  'assignments-editor': ParamAssignmentsEditor,
  'retry-policy': ParamRetryPolicyEditor,
};

const activeComponent = computed<Component>(
  () => WIDGET_COMPONENTS[props.meta.widget ?? ''] ?? ParamPrimitiveField,
);

const visible = computed(() =>
  isParamVisible(props.meta, props.params, props.defaults),
);

const label = computed(
  () =>
    `${props.meta.title || props.meta.key}${props.meta.required ? ' *' : ''}`,
);

const hint = computed(() => buildWorkflowParamHint(props.meta, t));

const showClear = computed(
  () =>
    !props.meta.required &&
    props.params[props.meta.key] !== undefined &&
    visible.value,
);
</script>

<template>
  <div v-if="visible">
    <FormItem layout="vertical" class="mb-1" :label="label" :tooltip="hint">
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
    </FormItem>
    <div v-if="showClear" class="-mt-1 mb-2 flex justify-end">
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
