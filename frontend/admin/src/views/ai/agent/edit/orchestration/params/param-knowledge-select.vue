<script lang="ts" setup>
import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed } from 'vue';

import {
  createKnowledgeSelectorSource,
  knowledgeSelectorColumns,
  knowledgeStatusOptions,
} from '@/components/selectors';
import { SelectorField } from '@mud/ui/business/selector';

import { useAgentDraftContext } from '../../../composables/agent-draft-context';

defineOptions({ name: 'ParamKnowledgeSelect' });

const props = defineProps<{
  meta: WorkflowParamMeta;
  params: Record<string, unknown>;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const { t } = useAgentDraftContext();

const source = createKnowledgeSelectorSource();

const keys = computed(() =>
  Array.isArray(props.params[props.meta.key])
    ? (props.params[props.meta.key] as unknown[])
        .map(String)
        .filter((item) => item.length > 0)
    : [],
);

function onUpdate(value: unknown) {
  const list = Array.isArray(value)
    ? value.map(String)
    : value !== null && value !== undefined && String(value)
      ? [String(value)]
      : [];
  emit('update:modelValue', list);
}
</script>

<template>
  <div>
    <SelectorField
      :columns="knowledgeSelectorColumns(t)"
      default-status="0"
      mode="multiple"
      :max-select="meta.maxItems ?? 16"
      :model-value="keys"
      :placeholder="t('pages.ai.agent.knowledgePlaceholder')"
      :source="source"
      :status-options="knowledgeStatusOptions(t)"
      :title="meta.title || meta.key"
      @update:model-value="onUpdate"
    />
    <div class="text-muted-foreground mt-1 text-xs">
      {{ t('pages.ai.agent.paramKnowledgeHint') }}
    </div>
  </div>
</template>
