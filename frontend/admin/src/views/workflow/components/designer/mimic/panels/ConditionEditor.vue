<script setup lang="ts">
import type {
  ConditionComparisonValue,
  ConditionScalar,
  WorkflowConditionOperator,
  WorkflowFieldDescriptor,
} from '@mud/workflow/core';

import { computed, ref, watch } from 'vue';

import { useI18n } from '@mud/ui/locales';
import {
  CONDITION_OPERATOR_LABELS,
  conditionSummary,
  decodeConditionAst,
  formFieldReference,
  mergeVariableOptions,
  parseCondition,
  serializeConditionAst,
  SYSTEM_VARIABLE_DESCRIPTORS,
  validateConditionDsl,
} from '@mud/workflow/core';
import {
  DictSelect,
  HandlerSelect,
  RemoteSelect,
} from '@mud/workflow/views/start';
import {
  Button,
  DatePicker,
  DateRangePicker,
  Input,
  InputNumber,
  Select,
  Switch,
  TextArea,
} from 'antdv-next';

defineOptions({ name: 'ConditionEditor' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    fieldDescriptors?: readonly WorkflowFieldDescriptor[];
    modelValue?: string;
  }>(),
  { disabled: false, fieldDescriptors: () => [], modelValue: '' },
);

const emit = defineEmits<{ 'update:modelValue': [string] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

type EditorMode = '' | 'advanced' | 'condition-v1';

const MODE_OPTIONS: { labelKey: string; value: EditorMode }[] = [
  {
    labelKey: 'pages.workflow.mimic.conditionEditor.modeOther',
    value: '',
  },
  {
    labelKey: 'pages.workflow.mimic.conditionEditor.modeVisual',
    value: 'condition-v1',
  },
  {
    labelKey: 'pages.workflow.mimic.conditionEditor.modeAdvanced',
    value: 'advanced',
  },
];
const modeOptions = computed(() =>
  MODE_OPTIONS.map((option) => ({
    label: t(option.labelKey),
    value: option.value,
  })),
);

const serialized = ref(props.modelValue ?? '');
const editorMode = ref<EditorMode>('');
const advancedText = ref('');
const conditionField = ref('');
const conditionOperator = ref<WorkflowConditionOperator>('eq');
const comparisonValue = ref<ConditionComparisonValue | null>(null);
const runtimeError = ref('');

const systemField = computed<undefined | WorkflowFieldDescriptor>(() => {
  if (!conditionField.value || conditionField.value.startsWith('formData.')) {
    return undefined;
  }
  return SYSTEM_VARIABLE_DESCRIPTORS.find(
    (item) => item.path === conditionField.value,
  );
});

const selectedDescriptor = computed(() => {
  if (systemField.value) return systemField.value;
  const path = conditionField.value.startsWith('formData.')
    ? conditionField.value.slice('formData.'.length)
    : '';
  return props.fieldDescriptors.find((field) => field.path === path);
});

const fieldOptions = computed(() => {
  const options = mergeVariableOptions(
    conditionField.value.startsWith('formData.')
      ? undefined
      : conditionField.value,
  ).map((item) => ({
    label: `${item.label}（${item.value}）`,
    value: item.value,
  }));
  for (const field of props.fieldDescriptors) {
    if (!field.conditionable) continue;
    const value = formFieldReference(field.path);
    if (!options.some((item) => item.value === value)) {
      options.push({
        label: `${field.title} (${value})`,
        value,
      });
    }
  }
  if (
    editorMode.value === 'condition-v1' &&
    conditionField.value &&
    !options.some((item) => item.value === conditionField.value)
  ) {
    options.push({
      label: t('pages.workflow.mimic.conditionEditor.currentField', {
        value: conditionField.value,
      }),
      value: conditionField.value,
    });
  }
  return options;
});

const operatorOptions = computed(() =>
  (selectedDescriptor.value?.allowedOperators ?? []).map((operator) => ({
    label: CONDITION_OPERATOR_LABELS[operator],
    value: operator,
  })),
);

const isMultiSelect = computed(
  () => selectedDescriptor.value?.valueShape === 'multiSelect',
);
const isRange = computed(
  () => selectedDescriptor.value?.valueShape === 'range',
);
const isRangeOperator = computed(
  () =>
    conditionOperator.value === 'between' ||
    conditionOperator.value === 'notBetween',
);
const isMembershipOperator = computed(
  () => conditionOperator.value === 'in' || conditionOperator.value === 'notIn',
);
const optionSource = computed(() => selectedDescriptor.value?.optionSource);
const staticOptions = computed(() =>
  (selectedDescriptor.value?.options ?? []).filter(
    (option) => !option.disabled,
  ),
);
const dateFormat = computed(() =>
  selectedDescriptor.value?.valueType === 'datetime'
    ? 'YYYY-MM-DD HH:mm:ss'
    : 'YYYY-MM-DD',
);

const arrayValue = computed<ConditionScalar[]>(() =>
  Array.isArray(comparisonValue.value)
    ? comparisonValue.value
    : isMultiSelect.value || isMembershipOperator.value
      ? []
      : ['', ''],
);
const scalarValue = computed(() =>
  Array.isArray(comparisonValue.value) ? null : comparisonValue.value,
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
  Array.isArray(comparisonValue.value) || scalarValue.value === null
    ? undefined
    : scalarValue.value,
);

const visualError = computed(() => {
  if (editorMode.value !== 'condition-v1') return null;
  if (!conditionField.value)
    return t('pages.workflow.mimic.conditionEditor.errorSelectField');
  const descriptor = selectedDescriptor.value;
  if (!descriptor)
    return t('pages.workflow.mimic.conditionEditor.errorFieldMissing');
  if (!descriptor.conditionable) {
    return (
      descriptor.unsupportedReason ??
      t('pages.workflow.mimic.conditionEditor.errorFieldUnsupported')
    );
  }
  if (!descriptor.allowedOperators.includes(conditionOperator.value)) {
    return t('pages.workflow.mimic.conditionEditor.errorOperatorUnsupported');
  }
  const value = comparisonValue.value;
  if (value === null)
    return t('pages.workflow.mimic.conditionEditor.errorSelectCompare');
  if (isMembershipOperator.value) {
    if (!Array.isArray(value) || value.length === 0)
      return t('pages.workflow.mimic.conditionEditor.errorSelectAtLeastOne');
  }
  if (isRangeOperator.value) {
    if (
      !Array.isArray(value) ||
      value.length !== 2 ||
      value.some((item) => item === null || item === '')
    ) {
      return t('pages.workflow.mimic.conditionEditor.errorRangeIncomplete');
    }
  }
  const values = Array.isArray(value) ? value : [value];
  for (const item of values) {
    if (
      ['date', 'datetime', 'dept', 'string', 'user'].includes(
        descriptor.valueType,
      ) &&
      typeof item !== 'string'
    ) {
      return t('pages.workflow.mimic.conditionEditor.errorTypeMismatch');
    }
    if (
      descriptor.valueType === 'number' &&
      (typeof item !== 'number' || !Number.isFinite(item))
    ) {
      return t('pages.workflow.mimic.conditionEditor.errorNumber');
    }
    if (descriptor.valueType === 'boolean' && typeof item !== 'boolean') {
      return t('pages.workflow.mimic.conditionEditor.errorBoolean');
    }
  }
  if (descriptor.options?.length) {
    const invalid = values.some(
      (item) =>
        item !== null &&
        !staticOptions.value.some((option) => option.value === item),
    );
    if (invalid)
      return t('pages.workflow.mimic.conditionEditor.errorNotInOptions');
  }
  if (optionSource.value?.kind === 'dict' && !optionSource.value.dictType) {
    return t('pages.workflow.mimic.conditionEditor.errorDictMissing');
  }
  if (optionSource.value?.kind === 'remote' && !optionSource.value.sourceKey) {
    return t('pages.workflow.mimic.conditionEditor.errorRemoteMissing');
  }
  return null;
});

const error = computed(() =>
  editorMode.value === 'condition-v1'
    ? (visualError.value ?? runtimeError.value)
    : validateConditionDsl(serialized.value),
);
const summary = computed(() => conditionSummary(serialized.value));

watch(
  () => props.modelValue,
  (value) => {
    const raw = value ?? '';
    if (raw === serialized.value) return;
    loadValue(raw);
  },
);

function loadValue(raw: string) {
  serialized.value = raw;
  runtimeError.value = '';
  const parsed = parseCondition(raw);
  if (!parsed.type) {
    editorMode.value = '';
    return;
  }
  if (parsed.type === 'condition-v1' && parsed.ast?.op === 'compare') {
    editorMode.value = 'condition-v1';
    conditionField.value = parsed.ast.field;
    conditionOperator.value = parsed.ast.operator;
    comparisonValue.value = parsed.ast.value;
    return;
  }
  editorMode.value = 'advanced';
  advancedText.value = raw;
}

function commitRaw(raw: string) {
  serialized.value = raw;
  if (raw !== (props.modelValue ?? '')) emit('update:modelValue', raw);
}

function resetValue() {
  if (isMultiSelect.value || isMembershipOperator.value) {
    comparisonValue.value = [];
  } else if (isRange.value || isRangeOperator.value) {
    comparisonValue.value = ['', ''];
  } else {
    comparisonValue.value = null;
  }
}

function commitVisual() {
  runtimeError.value = '';
  if (visualError.value) return;
  try {
    if (comparisonValue.value === null) return;
    commitRaw(
      serializeConditionAst({
        field: conditionField.value,
        op: 'compare',
        operator: conditionOperator.value,
        value: comparisonValue.value,
      }),
    );
  } catch (cause) {
    // 序列化也会执行体积与结构门禁；错误由下方预览区统一展示。
    runtimeError.value =
      cause instanceof Error
        ? cause.message
        : t('pages.workflow.mimic.conditionEditor.errorSerialize');
  }
}

function changeMode(mode: EditorMode) {
  editorMode.value = mode;
  if (mode === '') {
    commitRaw('');
    return;
  }
  if (mode === 'advanced') {
    advancedText.value = serialized.value;
    return;
  }
  const decoded = decodeConditionAst(serialized.value);
  if (decoded.ast?.op === 'compare') {
    conditionField.value = decoded.ast.field;
    conditionOperator.value = decoded.ast.operator;
    comparisonValue.value = decoded.ast.value;
  } else {
    conditionField.value = '';
    conditionOperator.value = 'eq';
    comparisonValue.value = null;
  }
}

function changeField(value: string) {
  conditionField.value = value;
  const descriptor = selectedDescriptor.value;
  conditionOperator.value = descriptor?.allowedOperators.includes(
    conditionOperator.value,
  )
    ? conditionOperator.value
    : (descriptor?.allowedOperators[0] ?? 'eq');
  resetValue();
  commitVisual();
}

function changeOperator(value: WorkflowConditionOperator) {
  conditionOperator.value = value;
  resetValue();
  commitVisual();
}

function coerceScalar(value: unknown): ConditionScalar {
  if (value === null || value === undefined) return '';
  switch (selectedDescriptor.value?.valueType) {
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

function changeScalar(value: unknown) {
  comparisonValue.value =
    value === null || value === undefined ? null : coerceScalar(value);
  commitVisual();
}

function changeMultiple(value: unknown) {
  const values = Array.isArray(value) ? value : [];
  comparisonValue.value = values.map(coerceScalar);
  commitVisual();
}

function changeRange(value: unknown) {
  const values = Array.isArray(value) ? value : [];
  comparisonValue.value = [
    values[0] === null || values[0] === undefined
      ? ''
      : coerceScalar(values[0]),
    values[1] === null || values[1] === undefined
      ? ''
      : coerceScalar(values[1]),
  ];
  commitVisual();
}

function changeRangeIndex(
  index: 0 | 1,
  value: null | number | string | undefined,
) {
  const next = [...arrayValue.value];
  next[index] = coerceScalar(value);
  comparisonValue.value = next;
  commitVisual();
}

function updateAdvanced(value?: number | string) {
  advancedText.value = String(value ?? '');
  commitRaw(advancedText.value);
}

loadValue(props.modelValue ?? '');
</script>

<template>
  <div class="flex flex-col gap-3">
    <div class="flex items-center gap-2">
      <span class="text-muted-foreground w-16 shrink-0 text-xs">{{
        $t('pages.workflow.mimic.conditionEditor.conditionType')
      }}</span>
      <Select
        :value="editorMode"
        :options="modeOptions"
        class="flex-1"
        :disabled="disabled"
        :status="error ? 'error' : undefined"
        @change="changeMode"
      />
    </div>
    <template v-if="editorMode === 'condition-v1'">
      <div class="flex items-center gap-2">
        <span class="text-muted-foreground w-16 shrink-0 text-xs">{{
          $t('pages.workflow.mimic.conditionEditor.field')
        }}</span>
        <Select
          :value="conditionField || undefined"
          :options="fieldOptions"
          class="min-w-0 flex-1"
          :disabled="disabled"
          :status="error ? 'error' : undefined"
          option-filter-prop="label"
          :placeholder="$t('pages.workflow.mimic.conditionEditor.selectField')"
          :aria-label="$t('pages.workflow.mimic.conditionEditor.selectField')"
          show-search
          @change="changeField"
        />
      </div>
      <div class="flex items-center gap-2">
        <span class="text-muted-foreground w-16 shrink-0 text-xs">{{
          $t('pages.workflow.mimic.conditionEditor.operator')
        }}</span>
        <Select
          :value="conditionOperator"
          :options="operatorOptions"
          class="min-w-0 flex-1"
          :disabled="disabled || !selectedDescriptor"
          :status="error ? 'error' : undefined"
          :placeholder="
            $t('pages.workflow.mimic.conditionEditor.selectOperator')
          "
          @change="changeOperator"
        />
      </div>
      <div class="flex items-center gap-2">
        <span class="text-muted-foreground w-16 shrink-0 text-xs">{{
          $t('pages.workflow.mimic.conditionEditor.compareValue')
        }}</span>
        <div class="min-w-0 flex-1">
          <DictSelect
            v-if="optionSource?.kind === 'dict'"
            :dict-type="optionSource.dictType"
            :model-value="comparisonValue as any"
            :multiple="isMultiSelect"
            :disabled="disabled || !selectedDescriptor"
            :placeholder="$t('pages.workflow.mimic.conditionEditor.selectDict')"
            @update:model-value="
              isMultiSelect ? changeMultiple($event) : changeScalar($event)
            "
          />
          <RemoteSelect
            v-else-if="optionSource?.kind === 'remote'"
            :source-key="optionSource.sourceKey"
            :model-value="comparisonValue as any"
            :multiple="isMultiSelect"
            :disabled="disabled || !selectedDescriptor"
            :placeholder="
              $t('pages.workflow.mimic.conditionEditor.selectRemote')
            "
            @update:model-value="
              isMultiSelect ? changeMultiple($event) : changeScalar($event)
            "
          />
          <HandlerSelect
            v-else-if="
              selectedDescriptor &&
              (selectedDescriptor.valueType === 'user' ||
                selectedDescriptor.valueType === 'dept') &&
              (selectedDescriptor.valueShape === 'singleSelect' ||
                selectedDescriptor.valueShape === 'multiSelect')
            "
            :handler-type="
              // i18n-ignore：handler-type 是引擎契约值，必须保持中文
              selectedDescriptor.valueType === 'dept' ? '部门' : '用户'
            "
            :model-value="comparisonValue as any"
            :multiple="isMultiSelect"
            :disabled="disabled"
            :placeholder="
              $t('pages.workflow.mimic.conditionEditor.selectHandler')
            "
            @update:model-value="
              isMultiSelect ? changeMultiple($event) : changeScalar($event)
            "
          />
          <Select
            v-else-if="optionSource?.kind === 'static'"
            :value="isMultiSelect ? arrayValue : selectValue"
            :options="staticOptions as any"
            :mode="isMultiSelect ? 'multiple' : undefined"
            :disabled="disabled || !selectedDescriptor"
            :status="error ? 'error' : undefined"
            option-filter-prop="label"
            :placeholder="
              $t('pages.workflow.mimic.conditionEditor.selectOption')
            "
            show-search
            allow-clear
            @update:value="
              isMultiSelect ? changeMultiple($event) : changeScalar($event)
            "
          />
          <DateRangePicker
            v-else-if="
              isRange &&
              (selectedDescriptor?.valueType === 'date' ||
                selectedDescriptor?.valueType === 'datetime')
            "
            :value="arrayValue as any"
            :value-format="dateFormat"
            :show-time="selectedDescriptor?.valueType === 'datetime'"
            :disabled="disabled || !selectedDescriptor"
            :status="error ? 'error' : undefined"
            class="w-full"
            @update:value="changeRange"
          />
          <div
            v-else-if="isRange"
            class="flex min-w-0 flex-1 items-center gap-1"
          >
            <InputNumber
              :value="typeof arrayValue[0] === 'number' ? arrayValue[0] : null"
              :disabled="disabled || !selectedDescriptor"
              :placeholder="$t('pages.workflow.mimic.conditionEditor.minValue')"
              class="min-w-0 flex-1"
              @update:value="changeRangeIndex(0, $event)"
            />
            <span class="text-muted-foreground text-xs">{{
              $t('pages.workflow.mimic.conditionEditor.to')
            }}</span>
            <InputNumber
              :value="typeof arrayValue[1] === 'number' ? arrayValue[1] : null"
              :disabled="disabled || !selectedDescriptor"
              :placeholder="$t('pages.workflow.mimic.conditionEditor.maxValue')"
              class="min-w-0 flex-1"
              @update:value="changeRangeIndex(1, $event)"
            />
          </div>
          <Switch
            v-else-if="selectedDescriptor?.valueType === 'boolean'"
            :checked="scalarValue === true"
            :disabled="disabled || !selectedDescriptor"
            @change="changeScalar"
          />
          <DatePicker
            v-else-if="
              selectedDescriptor?.valueType === 'date' ||
              selectedDescriptor?.valueType === 'datetime'
            "
            :value="
              (typeof scalarValue === 'string' ? scalarValue : undefined) as any
            "
            :value-format="dateFormat"
            :show-time="selectedDescriptor?.valueType === 'datetime'"
            :disabled="disabled || !selectedDescriptor"
            :status="error ? 'error' : undefined"
            class="w-full"
            @update:value="changeScalar"
          />
          <InputNumber
            v-else-if="
              selectedDescriptor?.valueType === 'number' && !isMultiSelect
            "
            :value="numberValue"
            :disabled="disabled || !selectedDescriptor"
            :status="error ? 'error' : undefined"
            :placeholder="
              $t('pages.workflow.mimic.conditionEditor.inputNumber')
            "
            class="w-full"
            @update:value="changeScalar"
          />
          <Select
            v-else-if="isMultiSelect"
            :value="arrayValue"
            mode="tags"
            :disabled="disabled || !selectedDescriptor"
            :status="error ? 'error' : undefined"
            :placeholder="$t('pages.workflow.mimic.conditionEditor.addCompare')"
            class="w-full"
            @update:value="changeMultiple"
          />
          <Input
            v-else-if="selectedDescriptor"
            :value="textValue"
            :disabled="disabled"
            :status="error ? 'error' : undefined"
            :placeholder="
              $t('pages.workflow.mimic.conditionEditor.inputCompare')
            "
            @update:value="changeScalar"
          />
          <span v-else class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.conditionEditor.selectFieldFirst')
          }}</span>
        </div>
      </div>
      <div class="text-muted-foreground text-xs">
        {{ $t('pages.workflow.mimic.conditionEditor.formFieldHint') }}
      </div>
    </template>
    <div v-else-if="editorMode === 'advanced'" class="flex flex-col gap-1">
      <div class="flex items-center justify-between gap-2">
        <span class="text-muted-foreground text-xs">{{
          $t('pages.workflow.mimic.conditionEditor.advancedLabel')
        }}</span>
        <Button
          size="small"
          :disabled="disabled"
          @click="changeMode('condition-v1')"
        >
          {{ $t('pages.workflow.mimic.conditionEditor.switchVisual') }}
        </Button>
      </div>
      <TextArea
        :value="advancedText"
        :rows="3"
        :placeholder="
          $t('pages.workflow.mimic.conditionEditor.advancedPlaceholder')
        "
        :disabled="disabled"
        :status="error ? 'error' : undefined"
        @update:value="updateAdvanced"
      />
    </div>
    <div v-else class="text-muted-foreground text-xs">
      {{ $t('pages.workflow.mimic.conditionEditor.otherHint') }}
    </div>
    <div class="text-muted-foreground text-xs">
      {{
        $t('pages.workflow.mimic.conditionEditor.preview', { value: summary })
      }}
    </div>
    <div v-if="error" class="text-xs text-red-500">{{ error }}</div>
  </div>
</template>
