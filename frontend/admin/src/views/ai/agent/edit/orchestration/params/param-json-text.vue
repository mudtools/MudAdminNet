<script lang="ts" setup>
import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';

defineOptions({ name: 'ParamJsonText' });

const props = defineProps<{
  meta: WorkflowParamMeta;
  params: Record<string, unknown>;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const { t } = useI18n();

const current = computed(() => {
  const raw = props.params[props.meta.key];
  return typeof raw === 'string' ? raw : '';
});
const draft = ref(current.value);
const invalid = ref(false);

watch(current, (value) => {
  if (value !== draft.value) {
    draft.value = value;
    invalid.value = false;
  }
});

function commit() {
  const text = draft.value.trim();
  if (!text) {
    invalid.value = false;
    emit('update:modelValue', undefined);
    return;
  }
  try {
    JSON.parse(text);
    invalid.value = false;
    emit('update:modelValue', draft.value);
  } catch {
    invalid.value = true;
  }
}

function formatDraft() {
  try {
    const parsed: unknown = JSON.parse(draft.value);
    draft.value = JSON.stringify(parsed, null, 2);
    invalid.value = false;
    emit('update:modelValue', draft.value);
  } catch {
    invalid.value = true;
  }
}
</script>

<template>
  <div>
    <div class="mb-1 flex justify-end">
      <a-button size="small" type="link" @click="formatDraft">
        {{ t('pages.ai.agent.paramFormatJson') }}
      </a-button>
    </div>
    <textarea
      v-model="draft"
      class="border-border bg-background w-full rounded-md border px-3 py-2 font-mono text-xs"
      :class="{ 'border-red-500': invalid }"
      :rows="meta.rows ?? 8"
      spellcheck="false"
      @blur="commit"
    />
    <div v-if="invalid" class="mt-1 text-xs text-red-500">
      {{ t('pages.ai.agent.paramJsonInvalid') }}
    </div>
  </div>
</template>
