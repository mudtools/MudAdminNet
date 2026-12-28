<script lang="ts" setup>
import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed } from 'vue';

import { FormSelect } from '@/components/global/form';

import { useAgentDraftContext } from '../../../composables/agent-draft-context';
import { useToolOptions } from './use-tool-options';

defineOptions({ name: 'ParamToolSelect' });

const props = defineProps<{
  meta: WorkflowParamMeta;
  params: Record<string, unknown>;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const { t } = useAgentDraftContext();
const { tools, loading, loadFailed, optionsReady, reload } = useToolOptions();

const multiple = computed(() => props.meta.kind === 'array');

const currentList = computed<string[]>(() => {
  const raw = props.params[props.meta.key];
  if (Array.isArray(raw)) {
    return raw.map(String).filter(Boolean);
  }
  return typeof raw === 'string' && raw ? [raw] : [];
});

const invalidValues = computed(() => {
  if (!optionsReady.value || loadFailed.value) {
    return [];
  }
  const known = new Set(tools.value.map((tool) => tool.name));
  return currentList.value.filter((name) => !known.has(name));
});

const selectOptions = computed(() => {
  const items = tools.value.map((tool) => ({
    label:
      `${tool.displayName || tool.name}（${tool.name}）` +
      (tool.writesData ? ` · ${t('pages.ai.agent.paramToolWriteTag')}` : ''),
    value: tool.name,
  }));
  for (const name of invalidValues.value) {
    items.push({
      label: t('pages.ai.agent.paramToolUnavailable', { name }),
      value: name,
    });
  }
  return items;
});

function onUpdate(value: unknown) {
  if (multiple.value) {
    emit('update:modelValue', Array.isArray(value) ? value.map(String) : []);
    return;
  }
  emit('update:modelValue', value ? String(value) : undefined);
}

function clearInvalid() {
  const invalid = new Set(invalidValues.value);
  const remaining = currentList.value.filter((name) => !invalid.has(name));
  emit(
    'update:modelValue',
    multiple.value ? remaining : (remaining[0] ?? undefined),
  );
}
</script>

<template>
  <div>
    <FormSelect
      style="width: 100%"
      :mode="multiple ? 'multiple' : undefined"
      :max-count="multiple ? (meta.maxItems ?? undefined) : undefined"
      :value="multiple ? currentList : currentList[0]"
      :options="selectOptions"
      :loading="loading"
      allow-clear
      show-search
      option-filter-prop="label"
      :placeholder="t('pages.ai.agent.paramToolPlaceholder')"
      @update:value="onUpdate"
    />
    <div
      v-if="loadFailed"
      class="mt-1 flex items-center gap-2 text-xs text-red-500"
    >
      <span>{{ t('pages.ai.agent.paramToolLoadFailed') }}</span>
      <a-button size="small" type="link" @click="reload()">
        {{ t('pages.ai.agent.paramRetry') }}
      </a-button>
    </div>
    <div v-else class="mt-1 flex items-center justify-between gap-2 text-xs">
      <span class="text-muted-foreground">
        {{
          t(
            meta.widget === 'tool-select' && !multiple
              ? 'pages.ai.agent.paramToolSingleHint'
              : 'pages.ai.agent.toolWhitelistHint',
          )
        }}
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
