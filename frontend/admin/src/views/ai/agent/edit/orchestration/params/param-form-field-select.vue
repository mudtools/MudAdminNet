<script lang="ts" setup>
import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed } from 'vue';
import { useI18n } from 'vue-i18n';

import { FormSelect } from '@/components/global/form';

defineOptions({ name: 'ParamFormFieldSelect' });

const props = defineProps<{
  meta: WorkflowParamMeta;
  params: Record<string, unknown>;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const { t } = useI18n();

const schemaFields = computed<null | string[]>(() => {
  const raw = props.params.formSchemaJson;
  if (typeof raw !== 'string' || !raw.trim()) {
    return null;
  }
  try {
    const parsed: unknown = JSON.parse(raw);
    if (
      typeof parsed !== 'object' ||
      parsed === null ||
      Array.isArray(parsed)
    ) {
      return null;
    }
    const properties = (parsed as Record<string, unknown>).properties;
    if (
      !properties ||
      typeof properties !== 'object' ||
      Array.isArray(properties)
    ) {
      return null;
    }
    return Object.keys(properties);
  } catch {
    return null;
  }
});

const selected = computed(() =>
  Array.isArray(props.params[props.meta.key])
    ? (props.params[props.meta.key] as unknown[]).map(String).filter(Boolean)
    : [],
);

const selectOptions = computed(() => {
  const labels = schemaFields.value ?? [];
  const items = labels.map((field) => ({ label: field, value: field }));
  const known = new Set(labels);
  for (const field of selected.value) {
    if (!known.has(field)) {
      items.push({ label: field, value: field });
    }
  }
  return items;
});
</script>

<template>
  <div>
    <FormSelect
      style="width: 100%"
      mode="multiple"
      :max-count="meta.maxItems ?? undefined"
      :value="selected"
      :options="selectOptions"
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
    <div
      v-if="schemaFields === null"
      class="text-muted-foreground mt-1 text-xs"
    >
      {{ t('pages.ai.agent.paramFormSchemaHint') }}
    </div>
  </div>
</template>
