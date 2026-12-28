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
const { tools, loading, loadFailed, reload } = useToolOptions();

const multiple = computed(() => props.meta.kind === 'array');

const currentList = computed<string[]>(() => {
  const raw = props.params[props.meta.key];
  if (Array.isArray(raw)) {
    return raw.map(String).filter(Boolean);
  }
  return typeof raw === 'string' && raw ? [raw] : [];
});

const selectOptions = computed(() => {
  const items = tools.value.map((tool) => ({
    label:
      `${tool.displayName || tool.name}（${tool.name}）` +
      (tool.writesData ? ` · ${t('pages.ai.agent.paramToolWriteTag')}` : ''),
    value: tool.name,
  }));
  const known = new Set(items.map((item) => item.value));
  for (const name of currentList.value) {
    if (!known.has(name)) {
      items.push({
        label: t('pages.ai.agent.paramToolUnavailable', { name }),
        value: name,
      });
    }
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
    <div v-else class="text-muted-foreground mt-1 text-xs">
      {{
        t(
          meta.widget === 'tool-select' && !multiple
            ? 'pages.ai.agent.paramToolSingleHint'
            : 'pages.ai.agent.toolWhitelistHint',
        )
      }}
    </div>
  </div>
</template>
