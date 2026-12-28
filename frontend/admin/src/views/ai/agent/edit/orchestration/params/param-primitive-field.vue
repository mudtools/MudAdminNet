<script lang="ts" setup>
import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed, ref, watch } from 'vue';

import {
  FormInput,
  FormInputNumber,
  FormSelect,
  FormTextArea,
} from '@/components/global/form';
import { RadioGroup, Switch } from 'antdv-next';

import { useAgentDraftContext } from '../../../composables/agent-draft-context';
import {
  fromWorkflowArrayValue,
  toWorkflowArrayValue,
} from '../../../composables/workflow-param-schema';

defineOptions({ name: 'ParamPrimitiveField' });

const props = defineProps<{
  meta: WorkflowParamMeta;
  params: Record<string, unknown>;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const { t } = useAgentDraftContext();

const value = computed(() => props.params[props.meta.key]);
const stringValue = computed(() =>
  typeof value.value === 'string' ? value.value : '',
);
const numericValue = computed(() =>
  typeof value.value === 'number' ? value.value : undefined,
);
const enumValue = computed(() => {
  if (typeof value.value === 'string' || typeof value.value === 'number') {
    return value.value;
  }
  const fallback = props.meta.defaultValue;
  return typeof fallback === 'string' || typeof fallback === 'number'
    ? fallback
    : undefined;
});

const isCode = computed(() => props.meta.widget === 'code-textarea');
const isRadio = computed(
  () =>
    props.meta.widget === 'radio-group' && props.meta.enumOptions.length > 0,
);
const enumArrayOptions = computed(() =>
  props.meta.itemEnumOptions.length > 0
    ? props.meta.itemEnumOptions
    : props.meta.enumOptions,
);
const isEnumArray = computed(
  () =>
    props.meta.kind === 'array' &&
    props.meta.arrayItemKind === 'enum' &&
    enumArrayOptions.value.length > 0,
);

const jsonDraft = ref('');
const jsonError = ref(false);

watch(
  value,
  (next) => {
    jsonDraft.value = JSON.stringify(next ?? null, null, 2);
    jsonError.value = false;
  },
  { immediate: true },
);

function commitJson() {
  try {
    const parsed: unknown = JSON.parse(jsonDraft.value);
    if (
      typeof parsed !== 'object' ||
      parsed === null ||
      Array.isArray(parsed)
    ) {
      throw new Error('expected object');
    }
    jsonError.value = false;
    emit('update:modelValue', parsed);
  } catch {
    jsonError.value = true;
  }
}

function onCodeTab(event: KeyboardEvent) {
  const target = event.target as HTMLTextAreaElement;
  const start = target.selectionStart;
  const end = target.selectionEnd;
  const next = `${stringValue.value.slice(0, start)}\t${stringValue.value.slice(end)}`;
  emit('update:modelValue', next);
}

function onNativeInput(event: Event) {
  emit('update:modelValue', (event.target as HTMLTextAreaElement).value);
}

function onTagsChange(values: unknown) {
  const items = Array.isArray(values) ? values.map(String) : [];
  emit('update:modelValue', toWorkflowArrayValue(items, props.meta.itemType));
}

const arrayJsonDraft = ref('');
const arrayJsonError = ref(false);

watch(
  () => (props.meta.arrayItemKind === 'object' ? value.value : undefined),
  (next) => {
    arrayJsonDraft.value = JSON.stringify(next ?? [], null, 2);
    arrayJsonError.value = false;
  },
  { immediate: true },
);

function commitArrayJson() {
  try {
    const parsed: unknown = JSON.parse(arrayJsonDraft.value);
    if (!Array.isArray(parsed)) {
      throw new Error('expected array');
    }
    arrayJsonError.value = false;
    emit('update:modelValue', parsed);
  } catch {
    arrayJsonError.value = true;
  }
}
</script>

<template>
  <div>
    <RadioGroup
      v-if="isRadio"
      :value="enumValue"
      :options="meta.enumOptions"
      @update:value="emit('update:modelValue', $event)"
    />
    <FormSelect
      v-else-if="meta.kind === 'string' && meta.enumOptions.length > 0"
      :value="enumValue"
      allow-clear
      show-search
      option-filter-prop="label"
      :options="meta.enumOptions"
      @update:value="emit('update:modelValue', $event ?? undefined)"
    />
    <textarea
      v-else-if="isCode"
      class="border-border bg-background w-full rounded-md border px-3 py-2 font-mono text-xs"
      :rows="meta.rows ?? 8"
      :value="stringValue"
      spellcheck="false"
      @keydown.tab.prevent="onCodeTab"
      @input="onNativeInput"
    />
    <FormTextArea
      v-else-if="meta.kind === 'string' && meta.multiline"
      :value="stringValue"
      :rows="meta.rows ?? 3"
      @update:value="emit('update:modelValue', $event)"
    />
    <FormInput
      v-else-if="meta.kind === 'string'"
      :value="stringValue"
      :maxlength="meta.maxLength"
      allow-clear
      @update:value="emit('update:modelValue', $event)"
    />
    <FormInputNumber
      v-else-if="meta.kind === 'integer' || meta.kind === 'number'"
      style="width: 100%"
      :max="meta.maximum"
      :min="meta.minimum"
      :step="meta.kind === 'integer' ? 1 : 0.1"
      :value="numericValue"
      @update:value="emit('update:modelValue', $event ?? undefined)"
    />
    <Switch
      v-else-if="meta.kind === 'boolean'"
      :checked="Boolean(value)"
      @update:checked="emit('update:modelValue', $event)"
    />
    <template v-else-if="meta.kind === 'array'">
      <FormSelect
        v-if="isEnumArray"
        style="width: 100%"
        mode="multiple"
        show-search
        option-filter-prop="label"
        :max-count="meta.maxItems ?? undefined"
        :value="fromWorkflowArrayValue(value)"
        :options="enumArrayOptions"
        @update:value="emit('update:modelValue', $event)"
      />
      <template v-else-if="meta.arrayItemKind !== 'object'">
        <FormSelect
          style="width: 100%"
          mode="tags"
          :max-count="meta.maxItems ?? undefined"
          :value="fromWorkflowArrayValue(value)"
          :token-separators="[',']"
          @update:value="onTagsChange"
        />
        <div class="text-muted-foreground mt-1 text-xs">
          {{ t('pages.ai.agent.paramTagsHint') }}
        </div>
      </template>
      <template v-else>
        <textarea
          v-model="arrayJsonDraft"
          class="border-border bg-background w-full rounded-md border px-3 py-2 font-mono text-xs"
          :class="{ 'border-red-500': arrayJsonError }"
          rows="4"
          @blur="commitArrayJson"
        />
        <div v-if="arrayJsonError" class="mt-1 text-xs text-red-500">
          {{ t('pages.ai.agent.paramJsonInvalid') }}
        </div>
      </template>
    </template>
    <template v-else-if="meta.kind === 'object'">
      <textarea
        class="border-border bg-background w-full rounded-md border px-3 py-2 font-mono text-xs"
        :class="{ 'border-red-500': jsonError }"
        rows="4"
        v-model="jsonDraft"
        @blur="commitJson"
      />
      <div v-if="jsonError" class="mt-1 text-xs text-red-500">
        {{ t('pages.ai.agent.paramJsonInvalid') }}
      </div>
    </template>
  </div>
</template>
