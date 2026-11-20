<script setup lang="ts">
import type { FormInstance, Rule } from 'antdv-next';

import { computed, ref, watch } from 'vue';

import { Form, FormItem, Input, Select } from 'antdv-next';

import {
  buildSkipCondition,
  isExpressionType,
  skipConditionPlaceholder,
  validateExpression,
} from '../../property/property-format';

defineOptions({ name: 'SkipPanel' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    /** 边表单（与容器共享引用） */
    modelValue?: Record<string, any>;
    /** 是否显示跳转名称/条件（仿钉钉模式隐藏） */
    skipConditionShow?: boolean;
  }>(),
  { disabled: false, modelValue: () => ({}), skipConditionShow: true },
);

const formRef = ref<FormInstance>();
const form = props.modelValue;

/** 条件方式选项（.NET 端沿用 SPRING_BOOT：default/spel 可用，snel 仅解析兼容） */
const conditionTypeOptions = [
  { label: '大于', value: 'gt' },
  { label: '大于等于', value: 'ge' },
  { label: '等于', value: 'eq' },
  { label: '不等于', value: 'ne' },
  { label: '小于', value: 'lt' },
  { label: '小于等于', value: 'le' },
  { label: '包含', value: 'like' },
  { label: '不包含', value: 'notLike' },
  { label: '默认', value: 'default' },
  { label: 'spel', value: 'spel' },
];

const expressFlag = computed(() => isExpressionType(form.conditionType));

const conditionRules = computed<Rule[]>(() => {
  const type = form.conditionType;
  if (!isExpressionType(type)) return [];
  return [
    { required: true, message: '请输入', trigger: 'change' },
    {
      validator: async (_rule: Rule, value: string) => {
        const error = validateExpression(type, value);
        if (error) throw new Error(error);
      },
      trigger: ['change', 'blur'],
    },
  ];
});

watch(
  () => [form.conditionType, form.condition, form.conditionValue],
  () => {
    form.skipCondition = buildSkipCondition({
      condition: form.condition,
      conditionType: form.conditionType,
      conditionValue: form.conditionValue,
    });
  },
);

function handleClear() {
  form.conditionType = '';
  form.condition = '';
  form.conditionValue = '';
  form.skipCondition = '';
}

async function validate(): Promise<boolean> {
  try {
    await formRef.value?.validate();
    return true;
  } catch {
    return false;
  }
}

defineExpose({ validate });
</script>

<template>
  <Form ref="formRef" :model="form" :disabled="disabled">
    <FormItem v-if="skipConditionShow" label="跳转名称" name="skipName">
      <Input v-model:value="form.skipName" placeholder="跳转名称" />
    </FormItem>
    <FormItem label="跳转类型" name="skipType">
      <Select
        v-model:value="form.skipType"
        :options="[
          { label: '审批通过', value: 'PASS' },
          { label: '退回', value: 'REJECT' },
        ]"
      />
    </FormItem>
    <FormItem
      v-if="skipConditionShow"
      label="跳转条件"
      name="skipCondition"
      :rules="conditionRules"
    >
      <div class="flex gap-2">
        <Input
          v-if="!expressFlag"
          v-model:value="form.condition"
          placeholder="条件名"
          class="w-[30%]"
        />
        <Select
          v-model:value="form.conditionType"
          :options="conditionTypeOptions"
          placeholder="请选择条件方式"
          :class="expressFlag ? 'w-[25%]' : 'w-[25%]'"
          allow-clear
          @clear="handleClear"
        />
        <Input
          v-model:value="form.conditionValue"
          :placeholder="skipConditionPlaceholder(form.conditionType)"
          class="min-w-0 flex-1"
        />
      </div>
    </FormItem>
  </Form>
</template>
