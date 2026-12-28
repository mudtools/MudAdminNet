<script lang="ts" setup>
import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';

import { Switch } from 'antdv-next';

defineOptions({ name: 'ParamJsonSchemaEditor' });

const props = defineProps<{
  meta: WorkflowParamMeta;
  params: Record<string, unknown>;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const { t } = useI18n();

function defaultExample() {
  return {
    type: 'object',
    properties: { answer: { type: 'string' } },
    required: ['answer'],
  };
}

function isPlainObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

const enabled = computed(() => isPlainObject(props.params[props.meta.key]));
const draft = ref('');
const invalid = ref(false);
let lastSerialized = '__init__';

watch(
  () => props.params[props.meta.key],
  (value) => {
    const serialized = JSON.stringify(value ?? null);
    if (serialized !== lastSerialized) {
      draft.value = isPlainObject(value) ? JSON.stringify(value, null, 2) : '';
      invalid.value = false;
      lastSerialized = serialized;
    }
  },
  { immediate: true },
);

function toggle(on: boolean) {
  if (!on) {
    lastSerialized = JSON.stringify(null);
    draft.value = '';
    invalid.value = false;
    emit('update:modelValue', undefined);
    return;
  }
  const example = defaultExample();
  draft.value = JSON.stringify(example, null, 2);
  lastSerialized = JSON.stringify(example);
  invalid.value = false;
  emit('update:modelValue', example);
}

function insertExample() {
  const example = defaultExample();
  draft.value = JSON.stringify(example, null, 2);
  lastSerialized = JSON.stringify(example);
  invalid.value = false;
  emit('update:modelValue', example);
}

function formatDraft() {
  try {
    const parsed: unknown = JSON.parse(draft.value);
    if (!isPlainObject(parsed)) {
      throw new Error('schema must be object');
    }
    draft.value = JSON.stringify(parsed, null, 2);
  } catch {
    invalid.value = true;
  }
}

function commitDraft() {
  if (!draft.value.trim()) {
    invalid.value = false;
    lastSerialized = JSON.stringify(null);
    emit('update:modelValue', undefined);
    return;
  }
  try {
    const parsed: unknown = JSON.parse(draft.value);
    if (!isPlainObject(parsed)) {
      throw new Error('schema must be object');
    }
    invalid.value = false;
    lastSerialized = JSON.stringify(parsed);
    emit('update:modelValue', parsed);
  } catch {
    invalid.value = true;
  }
}
</script>

<template>
  <div>
    <div class="mb-2 flex items-center gap-2">
      <Switch
        :checked="enabled"
        size="small"
        @update:checked="toggle(Boolean($event))"
      />
      <span class="text-xs">{{
        t('pages.ai.agent.paramEnableStructured')
      }}</span>
      <a-button v-if="enabled" size="small" type="link" @click="insertExample">
        {{ t('pages.ai.agent.paramInsertExample') }}
      </a-button>
      <a-button v-if="enabled" size="small" type="link" @click="formatDraft">
        {{ t('pages.ai.agent.paramFormatJson') }}
      </a-button>
    </div>
    <template v-if="enabled">
      <textarea
        v-model="draft"
        class="border-border bg-background w-full rounded-md border px-3 py-2 font-mono text-xs"
        :class="{ 'border-red-500': invalid }"
        rows="8"
        @blur="commitDraft"
      />
      <div v-if="invalid" class="mt-1 text-xs text-red-500">
        {{ t('pages.ai.agent.paramJsonObjectRequired') }}
      </div>
    </template>
  </div>
</template>
