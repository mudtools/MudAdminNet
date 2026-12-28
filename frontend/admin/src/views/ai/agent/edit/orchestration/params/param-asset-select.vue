<script lang="ts" setup>
import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed } from 'vue';

import { FormSelect } from '@/components/global/form';

import { useAgentDraftContext } from '../../../composables/agent-draft-context';

defineOptions({ name: 'ParamAssetSelect' });

const props = defineProps<{
  meta: WorkflowParamMeta;
  params: Record<string, unknown>;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const { draft, options, t } = useAgentDraftContext();

const isMcp = computed(() => props.meta.widget === 'mcp-select');

const candidates = computed(() => {
  if (isMcp.value) {
    return options.mcpServers.value.map((item) => ({
      label: item.name || String(item.id),
      value: String(item.id),
    }));
  }
  const selfId = draft.currentAgentId.value;
  return options.subAgents.value
    .filter(
      (item) => selfId === undefined || String(item.agentId) !== String(selfId),
    )
    .map((item) => ({
      label: item.name || String(item.agentId),
      value: String(item.agentId),
    }));
});

const selected = computed(() =>
  Array.isArray(props.params[props.meta.key])
    ? (props.params[props.meta.key] as unknown[]).map(String).filter(Boolean)
    : [],
);

const invalidValues = computed(() => {
  if (!options.optionsReady.value) {
    return [];
  }
  const known = new Set(candidates.value.map((item) => item.value));
  return selected.value.filter((id) => !known.has(id));
});

const selectOptions = computed(() => {
  const items = [...candidates.value];
  for (const id of invalidValues.value) {
    items.push({
      label: t('pages.ai.agent.paramAssetUnavailable', { id }),
      value: id,
    });
  }
  return items;
});

function clearInvalid() {
  const invalid = new Set(invalidValues.value);
  emit(
    'update:modelValue',
    selected.value.filter((id) => !invalid.has(id)),
  );
}
</script>

<template>
  <div>
    <FormSelect
      style="width: 100%"
      mode="multiple"
      :max-count="meta.maxItems ?? undefined"
      :value="selected"
      :options="selectOptions"
      :placeholder="
        t(
          isMcp
            ? 'pages.ai.agent.paramMcpPlaceholder'
            : 'pages.ai.agent.subAgentsPlaceholder',
        )
      "
      allow-clear
      show-search
      option-filter-prop="label"
      @update:value="
        emit(
          'update:modelValue',
          Array.isArray($event) ? $event.map(String) : [],
        )
      "
    />
    <div class="mt-1 flex items-center justify-between gap-2 text-xs">
      <span class="text-muted-foreground">
        {{ t('pages.ai.agent.paramAssetGrantHint') }}
      </span>
      <a-button
        v-if="invalidValues.length > 0"
        size="small"
        type="link"
        @click="clearInvalid"
      >
        {{ t('pages.ai.agent.paramClearInvalid') }}
      </a-button>
    </div>
  </div>
</template>
