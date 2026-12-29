<script lang="ts" setup>
import type { ModelPurpose } from '@/components/model-select';

import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed } from 'vue';

import { ModelSelect } from '@/components/model-select';

import { useAgentDraftContext } from '../../../composables/agent-draft-context';

defineOptions({ name: 'ParamModelSelect' });

const props = defineProps<{
  meta: WorkflowParamMeta;
  params: Record<string, unknown>;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const { options } = useAgentDraftContext();

const purpose = computed<ModelPurpose>(() =>
  props.meta.purpose === 'Rerank' ? 'Rerank' : 'Chat',
);

const modelOptions = computed(() =>
  purpose.value === 'Rerank'
    ? options.rerankModelOptions.value
    : options.chatModelList.value,
);

const selected = computed(() => {
  const raw = props.params[props.meta.key];
  return typeof raw === 'string' && raw ? raw : undefined;
});
</script>

<template>
  <ModelSelect
    :value="selected"
    style="width: 100%"
    source="system"
    :purpose="purpose"
    :options="modelOptions"
    :keep-unavailable="true"
    :allow-clear="!meta.required"
    @update:value="emit('update:modelValue', $event ?? undefined)"
  />
</template>
