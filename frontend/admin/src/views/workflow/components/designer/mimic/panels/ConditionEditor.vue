<script setup lang="ts">
import type { ConditionParts, ConditionType } from '../model/condition';

import { computed, ref, watch } from 'vue';

import { Button, Input, InputNumber, Select, TextArea } from 'antdv-next';

import {
  buildCondition,
  conditionSummary,
  isComparisonType,
  isExpressionType,
  parseCondition,
  validateConditionDsl,
} from '../model/condition';
import { mergeVariableOptions, variableType } from '../model/variables';

defineOptions({ name: 'ConditionEditor' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    modelValue?: string;
  }>(),
  { disabled: false, modelValue: '' },
);

const emit = defineEmits<{ 'update:modelValue': [string] }>();

const CUSTOM_VALUE = '__custom__';

const TYPE_OPTIONS: { label: string; value: ConditionType }[] = [
  { label: '其他情况（兜底）', value: '' },
  { label: '等于', value: 'eq' },
  { label: '不等于', value: 'ne' },
  { label: '大于', value: 'gt' },
  { label: '大于等于', value: 'ge' },
  { label: '小于', value: 'lt' },
  { label: '小于等于', value: 'le' },
  { label: '包含', value: 'like' },
  { label: '不包含', value: 'notLike' },
  { label: 'SpEL 表达式', value: 'spel' },
  { label: 'SNEL 表达式', value: 'snel' },
  { label: '默认表达式', value: 'default' },
];

const parts = ref<ConditionParts>(parseCondition(props.modelValue));
const customMode = ref(false);

const comparison = computed(() => isComparisonType(parts.value.type));
const expression = computed(() => isExpressionType(parts.value.type));
const error = computed(() => validateConditionDsl(buildCondition(parts.value)));
const summary = computed(() => conditionSummary(buildCondition(parts.value)));
const valueType = computed(() => variableType(parts.value.variable));
const variableOptions = computed(() => [
  ...mergeVariableOptions(parts.value.variable).map((item) => ({
    label: item.label,
    value: item.value,
  })),
  { label: '自定义变量…', value: CUSTOM_VALUE },
]);
const numberValue = computed(() => {
  if (parts.value.value === '') return null;
  const num = Number(parts.value.value);
  return Number.isNaN(num) ? null : num;
});

watch(
  () => props.modelValue,
  (value) => {
    if (buildCondition(parts.value) === (value ?? '')) return;
    parts.value = parseCondition(value);
    customMode.value = false;
  },
);

function update(next: Partial<ConditionParts>) {
  parts.value = { ...parts.value, ...next };
  emit('update:modelValue', buildCondition(parts.value));
}

function handleTypeChange(type: ConditionType) {
  if (type === '') {
    parts.value = { type: '', variable: '', value: '' };
    emit('update:modelValue', '');
    return;
  }
  update({ type });
}

function handleVariableChange(value: string) {
  if (value === CUSTOM_VALUE) {
    customMode.value = true;
    return;
  }
  customMode.value = false;
  update({ variable: value });
}

function handleNumberValue(value: null | number | string | undefined) {
  update({ value: value === null || value === undefined ? '' : String(value) });
}
</script>

<template>
  <div class="flex flex-col gap-3">
    <div class="flex items-center gap-2">
      <span class="text-muted-foreground w-16 shrink-0 text-xs">条件类型</span>
      <Select
        :value="parts.type"
        :options="TYPE_OPTIONS"
        class="flex-1"
        :disabled="disabled"
        :status="error ? 'error' : undefined"
        @change="handleTypeChange"
      />
    </div>
    <template v-if="comparison">
      <div class="flex items-center gap-2">
        <span class="text-muted-foreground w-16 shrink-0 text-xs">字段</span>
        <div v-if="customMode" class="flex min-w-0 flex-1 gap-1">
          <Input
            :value="parts.variable"
            placeholder="如 amount / leaveDays"
            :disabled="disabled"
            :status="error ? 'error' : undefined"
            @update:value="(value: string) => update({ variable: value })"
          />
          <Button size="small" @click="customMode = false">从列表选择</Button>
        </div>
        <div v-else class="flex min-w-0 flex-1 gap-1">
          <Select
            :value="parts.variable || undefined"
            :options="variableOptions"
            class="min-w-0 flex-1"
            :disabled="disabled"
            :status="error ? 'error' : undefined"
            option-filter-prop="label"
            placeholder="请选择条件字段"
            show-search
            @change="handleVariableChange"
          />
          <Button size="small" @click="customMode = true">自定义</Button>
        </div>
      </div>
      <div class="flex items-center gap-2">
        <span class="text-muted-foreground w-16 shrink-0 text-xs">比较值</span>
        <InputNumber
          v-if="valueType === 'number'"
          :value="numberValue"
          class="min-w-0 flex-1"
          :disabled="disabled"
          placeholder="请输入数值"
          @update:value="handleNumberValue"
        />
        <Input
          v-else
          :value="parts.value"
          class="min-w-0 flex-1"
          placeholder="如 1000 / 紧急"
          :disabled="disabled"
          :status="error ? 'error' : undefined"
          @update:value="
            (value: string) => update({ value: String(value ?? '') })
          "
        />
      </div>
      <div class="text-muted-foreground text-xs">
        多条件（且/或）请使用表达式模式。
      </div>
    </template>
    <div v-else-if="expression" class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">表达式</span>
      <TextArea
        :value="parts.value"
        :rows="3"
        placeholder="如 #{#leaveDays > 2} / ${flag > 4}"
        :disabled="disabled"
        :status="error ? 'error' : undefined"
        @update:value="
          (value?: number | string) => update({ value: String(value ?? '') })
        "
      />
    </div>
    <div v-else class="text-muted-foreground text-xs">
      未设置条件时作为「其他情况」兜底，仅在以上条件都未命中时流转。
    </div>
    <div class="text-muted-foreground text-xs">预览：{{ summary }}</div>
    <div v-if="error" class="text-xs text-red-500">{{ error }}</div>
  </div>
</template>
