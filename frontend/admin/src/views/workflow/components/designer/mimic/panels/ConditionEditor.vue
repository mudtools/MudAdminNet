<script setup lang="ts">
import type {
  ConditionComparisonValue,
  ConditionScalar,
  WorkflowConditionOperator,
  WorkflowFieldDescriptor,
} from '@mud/workflow/core';

import { computed, ref, watch } from 'vue';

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
  Button,
  DatePicker,
  DateRangePicker,
  Input,
  InputNumber,
  Select,
  Switch,
  TextArea,
} from 'antdv-next';

import DictSelect from '../../../form-controls/dict-select.vue';
import HandlerSelect from '../../../form-controls/handler-select.vue';
import RemoteSelect from '../../../form-controls/remote-select.vue';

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

type EditorMode = '' | 'advanced' | 'condition-v1';

const MODE_OPTIONS: { label: string; value: EditorMode }[] = [
  { label: '其他情况（兜底）', value: '' },
  { label: '可视化单条件', value: 'condition-v1' },
  { label: '高级表达式 / DSL', value: 'advanced' },
];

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
      label: `当前字段：${conditionField.value}`,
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
  if (!conditionField.value) return '请选择条件字段';
  const descriptor = selectedDescriptor.value;
  if (!descriptor) return '条件字段不存在或不可配置';
  if (!descriptor.conditionable) {
    return descriptor.unsupportedReason ?? '该字段不支持条件';
  }
  if (!descriptor.allowedOperators.includes(conditionOperator.value)) {
    return '该字段不支持当前运算符';
  }
  const value = comparisonValue.value;
  if (value === null) return '请选择比较值';
  if (isMembershipOperator.value) {
    if (!Array.isArray(value) || value.length === 0)
      return '请至少选择一个比较值';
  }
  if (isRangeOperator.value) {
    if (
      !Array.isArray(value) ||
      value.length !== 2 ||
      value.some((item) => item === null || item === '')
    ) {
      return '请选择完整的区间值';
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
      return '比较值与字段类型不匹配';
    }
    if (
      descriptor.valueType === 'number' &&
      (typeof item !== 'number' || !Number.isFinite(item))
    ) {
      return '比较值必须是数字';
    }
    if (descriptor.valueType === 'boolean' && typeof item !== 'boolean') {
      return '比较值必须是布尔值';
    }
  }
  if (descriptor.options?.length) {
    const invalid = values.some(
      (item) =>
        item !== null &&
        !staticOptions.value.some((option) => option.value === item),
    );
    if (invalid) return '比较值不在有效静态选项中';
  }
  if (optionSource.value?.kind === 'dict' && !optionSource.value.dictType) {
    return '字典字段缺少字典类型';
  }
  if (optionSource.value?.kind === 'remote' && !optionSource.value.sourceKey) {
    return '远程字段缺少登记数据源';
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
      cause instanceof Error ? cause.message : '条件序列化失败';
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
      <span class="text-muted-foreground w-16 shrink-0 text-xs">条件类型</span>
      <Select
        :value="editorMode"
        :options="MODE_OPTIONS"
        class="flex-1"
        :disabled="disabled"
        :status="error ? 'error' : undefined"
        @change="changeMode"
      />
    </div>
    <template v-if="editorMode === 'condition-v1'">
      <div class="flex items-center gap-2">
        <span class="text-muted-foreground w-16 shrink-0 text-xs">字段</span>
        <Select
          :value="conditionField || undefined"
          :options="fieldOptions"
          class="min-w-0 flex-1"
          :disabled="disabled"
          :status="error ? 'error' : undefined"
          option-filter-prop="label"
          placeholder="请选择条件字段"
          show-search
          @change="changeField"
        />
      </div>
      <div class="flex items-center gap-2">
        <span class="text-muted-foreground w-16 shrink-0 text-xs">运算符</span>
        <Select
          :value="conditionOperator"
          :options="operatorOptions"
          class="min-w-0 flex-1"
          :disabled="disabled || !selectedDescriptor"
          :status="error ? 'error' : undefined"
          placeholder="请选择运算符"
          @change="changeOperator"
        />
      </div>
      <div class="flex items-center gap-2">
        <span class="text-muted-foreground w-16 shrink-0 text-xs">比较值</span>
        <div class="min-w-0 flex-1">
          <DictSelect
            v-if="optionSource?.kind === 'dict'"
            :dict-type="optionSource.dictType"
            :model-value="comparisonValue as any"
            :multiple="isMultiSelect"
            :disabled="disabled || !selectedDescriptor"
            placeholder="请选择字典值"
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
            placeholder="请选择远程选项"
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
              selectedDescriptor.valueType === 'dept' ? '部门' : '用户'
            "
            :model-value="comparisonValue as any"
            :multiple="isMultiSelect"
            :disabled="disabled"
            placeholder="请选择人员或部门"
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
            placeholder="请选择选项"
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
              placeholder="最小值"
              class="min-w-0 flex-1"
              @update:value="changeRangeIndex(0, $event)"
            />
            <span class="text-muted-foreground text-xs">至</span>
            <InputNumber
              :value="typeof arrayValue[1] === 'number' ? arrayValue[1] : null"
              :disabled="disabled || !selectedDescriptor"
              placeholder="最大值"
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
            placeholder="请输入数值"
            class="w-full"
            @update:value="changeScalar"
          />
          <Select
            v-else-if="isMultiSelect"
            :value="arrayValue"
            mode="tags"
            :disabled="disabled || !selectedDescriptor"
            :status="error ? 'error' : undefined"
            placeholder="输入后回车添加比较值"
            class="w-full"
            @update:value="changeMultiple"
          />
          <Input
            v-else-if="selectedDescriptor"
            :value="textValue"
            :disabled="disabled"
            :status="error ? 'error' : undefined"
            placeholder="请输入比较值"
            @update:value="changeScalar"
          />
          <span v-else class="text-muted-foreground text-xs"
            >请先选择有效字段</span
          >
        </div>
      </div>
      <div class="text-muted-foreground text-xs">
        表单字段统一引用 formData.&lt;path&gt;；多条件请使用高级表达式。
      </div>
    </template>
    <div v-else-if="editorMode === 'advanced'" class="flex flex-col gap-1">
      <div class="flex items-center justify-between gap-2">
        <span class="text-muted-foreground text-xs">表达式 / 条件 DSL</span>
        <Button
          size="small"
          :disabled="disabled"
          @click="changeMode('condition-v1')"
        >
          切换可视化
        </Button>
      </div>
      <TextArea
        :value="advancedText"
        :rows="3"
        placeholder="如 #{#leaveDays > 2}、spel@@...、snel@@... 或条件 DSL"
        :disabled="disabled"
        :status="error ? 'error' : undefined"
        @update:value="updateAdvanced"
      />
    </div>
    <div v-else class="text-muted-foreground text-xs">
      未设置条件时作为「其他情况」兜底，仅在以上条件都未命中时流转。
    </div>
    <div class="text-muted-foreground text-xs">预览：{{ summary }}</div>
    <div v-if="error" class="text-xs text-red-500">{{ error }}</div>
  </div>
</template>
