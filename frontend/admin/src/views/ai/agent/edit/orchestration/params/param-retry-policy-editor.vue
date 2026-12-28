<script lang="ts" setup>
import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed } from 'vue';
import { useI18n } from 'vue-i18n';

import { FormInputNumber, FormSelect } from '@/components/global/form';
import { Switch } from 'antdv-next';

import { readSchemaEnumOptions } from '../../../composables/workflow-param-schema';

defineOptions({ name: 'ParamRetryPolicyEditor' });

const props = defineProps<{
  meta: WorkflowParamMeta;
  params: Record<string, unknown>;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const { t } = useI18n();

const retryOnOptions = computed(() => {
  const propsRaw = props.meta.raw.properties;
  if (!propsRaw || typeof propsRaw !== 'object') {
    return [];
  }
  const retryOn = (propsRaw as Record<string, unknown>).retryOn;
  if (!retryOn || typeof retryOn !== 'object') {
    return [];
  }
  return readSchemaEnumOptions((retryOn as Record<string, unknown>).items);
});

const current = computed(() => {
  const raw = props.params[props.meta.key];
  return raw && typeof raw === 'object' && !Array.isArray(raw)
    ? (raw as Record<string, unknown>)
    : undefined;
});

const enabled = computed(() => current.value !== undefined);

function toggle(on: boolean) {
  if (!on) {
    emit('update:modelValue', undefined);
    return;
  }
  const maxAttempts = props.meta.raw.properties as
    Record<string, { minimum?: number }> | undefined;
  emit('update:modelValue', {
    maxAttempts: Number(maxAttempts?.maxAttempts?.minimum ?? 1),
  });
}

function fieldSchema(field: string) {
  const properties = props.meta.raw.properties;
  if (!properties || typeof properties !== 'object') {
    return {};
  }
  const item = (properties as Record<string, unknown>)[field];
  return item && typeof item === 'object'
    ? (item as Record<string, unknown>)
    : {};
}

function numericField(field: string, value: unknown) {
  const schema = fieldSchema(field);
  return {
    title: typeof schema.title === 'string' ? schema.title : field,
    min: typeof schema.minimum === 'number' ? schema.minimum : undefined,
    max: typeof schema.maximum === 'number' ? schema.maximum : undefined,
    value: typeof value === 'number' ? value : undefined,
  };
}

function updateField(field: string, value: unknown) {
  if (!current.value) {
    return;
  }
  const next = { ...current.value };
  if (value === undefined) {
    delete next[field];
  } else {
    next[field] = value;
  }
  emit('update:modelValue', next);
}

function updateRetryOn(value: unknown) {
  const list = Array.isArray(value) ? value : [];
  updateField('retryOn', list.length > 0 ? list : undefined);
}
</script>

<template>
  <div class="border-border space-y-2 rounded border p-2">
    <div class="flex items-center gap-2">
      <Switch
        :checked="enabled"
        size="small"
        @update:checked="toggle(Boolean($event))"
      />
      <span class="text-xs">{{ t('pages.ai.agent.paramEnableRetry') }}</span>
    </div>
    <template v-if="enabled && current">
      <div
        v-for="field in ['maxAttempts', 'initialDelayMs', 'backoffFactor']"
        :key="field"
      >
        <div class="text-muted-foreground mb-1 text-xs">
          {{ numericField(field, current[field]).title }}
        </div>
        <FormInputNumber
          style="width: 100%"
          :min="numericField(field, current[field]).min"
          :max="numericField(field, current[field]).max"
          :step="field === 'backoffFactor' ? 0.1 : 1"
          :value="numericField(field, current[field]).value"
          @update:value="updateField(field, $event ?? undefined)"
        />
      </div>
      <div>
        <div class="text-muted-foreground mb-1 text-xs">
          {{ fieldSchema('retryOn').title || 'retryOn' }}
        </div>
        <FormSelect
          style="width: 100%"
          mode="multiple"
          show-search
          option-filter-prop="label"
          :options="retryOnOptions"
          :value="Array.isArray(current.retryOn) ? current.retryOn : []"
          allow-clear
          @update:value="updateRetryOn"
        />
      </div>
    </template>
  </div>
</template>
