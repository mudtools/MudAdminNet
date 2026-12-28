<script setup lang="ts">
import type {
  ConditionComparisonValue,
  ConditionScalar,
  WorkflowConditionOperator,
  WorkflowFieldDescriptor,
} from '@mud/workflow/core';

import { computed } from 'vue';

import {
  DictSelect,
  HandlerSelect,
  RemoteSelect,
} from '@mud/workflow/views/start';
import {
  DatePicker,
  DateRangePicker,
  Input,
  InputNumber,
  Select,
  Switch,
} from 'antdv-next';

const props = withDefaults(
  defineProps<{
    descriptor?: null | WorkflowFieldDescriptor;
    disabled?: boolean;
    invalid?: boolean;
    modelValue?: ConditionComparisonValue | null;
    operator: WorkflowConditionOperator;
  }>(),
  { disabled: false, descriptor: null, modelValue: null, invalid: false },
);

const emit = defineEmits<{
  'update:modelValue': [ConditionComparisonValue | null];
}>();

const descriptor = computed(() => props.descriptor ?? null);
const isMultiSelect = computed(
  () => descriptor.value?.valueShape === 'multiSelect',
);
const isRange = computed(() => descriptor.value?.valueShape === 'range');
const isRangeOperator = computed(
  () => props.operator === 'between' || props.operator === 'notBetween',
);
const isMembershipOperator = computed(
  () => props.operator === 'in' || props.operator === 'notIn',
);
const optionSource = computed(() => descriptor.value?.optionSource);
const staticOptions = computed(() =>
  (descriptor.value?.options ?? []).filter((option) => !option.disabled),
);
const dateFormat = computed(() =>
  descriptor.value?.valueType === 'datetime'
    ? 'YYYY-MM-DD HH:mm:ss'
    : 'YYYY-MM-DD',
);

const arrayValue = computed<ConditionScalar[]>(() =>
  Array.isArray(props.modelValue)
    ? props.modelValue
    : isMultiSelect.value || isMembershipOperator.value
      ? []
      : ['', ''],
);
const scalarValue = computed(() =>
  Array.isArray(props.modelValue) ? null : props.modelValue,
);
const textValue = computed(() =>
  scalarValue.value === null || scalarValue.value === undefined
    ? ''
    : String(scalarValue.value),
);
const numberValue = computed(() =>
  typeof scalarValue.value === 'number' ? scalarValue.value : null,
);
const selectValue = computed(() =>
  Array.isArray(props.modelValue) || scalarValue.value === null
    ? undefined
    : scalarValue.value,
);

function coerceScalar(value: unknown): ConditionScalar {
  if (value === null || value === undefined) return '';
  switch (descriptor.value?.valueType) {
    case 'boolean':
      return value === true || value === 'true';
    case 'number': {
      const number = Number(value);
      return Number.isFinite(number) ? number : '';
    }
    default:
      return String(value);
  }
}

function resetValue() {
  if (isMultiSelect.value || isMembershipOperator.value) {
    emit('update:modelValue', []);
    return;
  }
  if (isRange.value || isRangeOperator.value) {
    emit('update:modelValue', ['', '']);
    return;
  }
  emit('update:modelValue', null);
}

function changeScalar(value: unknown) {
  emit(
    'update:modelValue',
    value === null || value === undefined ? null : coerceScalar(value),
  );
}

function changeMultiple(value: unknown) {
  const values = Array.isArray(value) ? value : [];
  emit(
    'update:modelValue',
    values.map((item) => coerceScalar(item)),
  );
}

function changeRange(value: unknown) {
  const values = Array.isArray(value) ? value : [];
  emit('update:modelValue', [
    values[0] === null || values[0] === undefined
      ? ''
      : coerceScalar(values[0]),
    values[1] === null || values[1] === undefined
      ? ''
      : coerceScalar(values[1]),
  ]);
}

function changeRangeIndex(
  index: 0 | 1,
  value: null | number | string | undefined,
) {
  const next = [...arrayValue.value];
  next[index] = coerceScalar(value);
  emit('update:modelValue', next);
}

defineExpose({ resetValue });
</script>

<template>
  <div class="min-w-0 flex-1">
    <DictSelect
      v-if="optionSource?.kind === 'dict'"
      :dict-type="optionSource.dictType"
      :model-value="modelValue as any"
      :multiple="isMultiSelect"
      :disabled="disabled || !descriptor"
      :placeholder="$t('pages.workflow.mimic.conditionEditor.selectDict')"
      @update:model-value="
        isMultiSelect ? changeMultiple($event) : changeScalar($event)
      "
    />
    <RemoteSelect
      v-else-if="optionSource?.kind === 'remote'"
      :source-key="optionSource.sourceKey"
      :model-value="modelValue as any"
      :multiple="isMultiSelect"
      :disabled="disabled || !descriptor"
      :placeholder="$t('pages.workflow.mimic.conditionEditor.selectRemote')"
      @update:model-value="
        isMultiSelect ? changeMultiple($event) : changeScalar($event)
      "
    />
    <HandlerSelect
      v-else-if="
        descriptor &&
        (descriptor.valueType === 'user' || descriptor.valueType === 'dept') &&
        (descriptor.valueShape === 'singleSelect' ||
          descriptor.valueShape === 'multiSelect')
      "
      :handler-type="
        // i18n-ignore：handler-type 是引擎契约值，必须保持中文
        descriptor.valueType === 'dept' ? '部门' : '用户'
      "
      :model-value="modelValue as any"
      :multiple="isMultiSelect"
      :disabled="disabled"
      :placeholder="$t('pages.workflow.mimic.conditionEditor.selectHandler')"
      @update:model-value="
        isMultiSelect ? changeMultiple($event) : changeScalar($event)
      "
    />
    <Select
      v-else-if="optionSource?.kind === 'static'"
      :value="isMultiSelect ? arrayValue : selectValue"
      :options="staticOptions as any"
      :mode="isMultiSelect ? 'multiple' : undefined"
      :disabled="disabled || !descriptor"
      :status="invalid ? 'error' : undefined"
      option-filter-prop="label"
      :placeholder="$t('pages.workflow.mimic.conditionEditor.selectOption')"
      show-search
      allow-clear
      @update:value="
        isMultiSelect ? changeMultiple($event) : changeScalar($event)
      "
    />
    <DateRangePicker
      v-else-if="
        isRange &&
        (descriptor?.valueType === 'date' ||
          descriptor?.valueType === 'datetime')
      "
      :value="arrayValue as any"
      :value-format="dateFormat"
      :show-time="descriptor?.valueType === 'datetime'"
      :disabled="disabled || !descriptor"
      :status="invalid ? 'error' : undefined"
      class="w-full"
      @update:value="changeRange"
    />
    <div v-else-if="isRange" class="flex min-w-0 flex-1 items-center gap-1">
      <InputNumber
        :value="typeof arrayValue[0] === 'number' ? arrayValue[0] : null"
        :disabled="disabled || !descriptor"
        :placeholder="$t('pages.workflow.mimic.conditionEditor.minValue')"
        class="min-w-0 flex-1"
        @update:value="changeRangeIndex(0, $event)"
      />
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.conditionEditor.to')
      }}</span>
      <InputNumber
        :value="typeof arrayValue[1] === 'number' ? arrayValue[1] : null"
        :disabled="disabled || !descriptor"
        :placeholder="$t('pages.workflow.mimic.conditionEditor.maxValue')"
        class="min-w-0 flex-1"
        @update:value="changeRangeIndex(1, $event)"
      />
    </div>
    <Switch
      v-else-if="descriptor?.valueType === 'boolean'"
      :checked="scalarValue === true"
      :disabled="disabled || !descriptor"
      @change="changeScalar"
    />
    <DatePicker
      v-else-if="
        descriptor?.valueType === 'date' || descriptor?.valueType === 'datetime'
      "
      :value="
        (typeof scalarValue === 'string' ? scalarValue : undefined) as any
      "
      :value-format="dateFormat"
      :show-time="descriptor?.valueType === 'datetime'"
      :disabled="disabled || !descriptor"
      :status="invalid ? 'error' : undefined"
      class="w-full"
      @update:value="changeScalar"
    />
    <InputNumber
      v-else-if="descriptor?.valueType === 'number' && !isMultiSelect"
      :value="numberValue"
      :disabled="disabled || !descriptor"
      :status="invalid ? 'error' : undefined"
      :placeholder="$t('pages.workflow.mimic.conditionEditor.inputNumber')"
      class="w-full"
      @update:value="changeScalar"
    />
    <Select
      v-else-if="isMultiSelect"
      :value="arrayValue"
      mode="tags"
      :disabled="disabled || !descriptor"
      :status="invalid ? 'error' : undefined"
      :placeholder="$t('pages.workflow.mimic.conditionEditor.addCompare')"
      class="w-full"
      @update:value="changeMultiple"
    />
    <Input
      v-else-if="descriptor"
      :value="textValue"
      :disabled="disabled"
      :status="invalid ? 'error' : undefined"
      :placeholder="$t('pages.workflow.mimic.conditionEditor.inputCompare')"
      @update:value="changeScalar"
    />
    <span v-else class="text-muted-foreground text-xs">{{
      $t('pages.workflow.mimic.conditionEditor.selectFieldFirst')
    }}</span>
  </div>
</template>
