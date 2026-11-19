<script setup lang="ts">
import type { ConditionParts, ConditionType } from '../model/condition';

import { computed, ref, watch } from 'vue';

import { Input, Select, TextArea } from 'antdv-next';

import {
  buildCondition,
  conditionSummary,
  isComparisonType,
  isExpressionType,
  parseCondition,
  validateConditionDsl,
} from '../model/condition';

defineOptions({ name: 'ConditionEditor' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    modelValue?: string;
  }>(),
  { disabled: false, modelValue: '' },
);

const emit = defineEmits<{ 'update:modelValue': [string] }>();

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

const comparison = computed(() => isComparisonType(parts.value.type));
const expression = computed(() => isExpressionType(parts.value.type));
const error = computed(() => validateConditionDsl(buildCondition(parts.value)));
const summary = computed(() => conditionSummary(buildCondition(parts.value)));

watch(
  () => props.modelValue,
  (value) => {
    if (buildCondition(parts.value) === (value ?? '')) return;
    parts.value = parseCondition(value);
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
        @change="handleTypeChange"
      />
    </div>
    <template v-if="comparison">
      <div class="flex items-center gap-2">
        <span class="text-muted-foreground w-16 shrink-0 text-xs">变量</span>
        <Input
          :value="parts.variable"
          placeholder="如 amount / leaveDays"
          :disabled="disabled"
          @update:value="(value: string) => update({ variable: value })"
        />
      </div>
      <div class="flex items-center gap-2">
        <span class="text-muted-foreground w-16 shrink-0 text-xs">比较值</span>
        <Input
          :value="parts.value"
          placeholder="如 1000 / 紧急"
          :disabled="disabled"
          @update:value="
            (value?: number | string) => update({ value: String(value ?? '') })
          "
        />
      </div>
    </template>
    <div v-else-if="expression" class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">表达式</span>
      <TextArea
        :value="parts.value"
        :rows="3"
        placeholder="如 #{#leaveDays > 2} / ${flag > 4}"
        :disabled="disabled"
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
