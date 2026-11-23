<!--
  字典选择控件（运行期）：选项来自字典缓存（按 props.dictType 拉取并缓存），
  存储值为字典值；multiple=true 时提交值数组。
-->
<script setup lang="ts">
import { computed } from 'vue';

import { getDictOptions } from '@/utils/dict';
import { Select } from 'antdv-next';

const props = withDefaults(
  defineProps<{
    /** 字典类型编码（字典管理中的类型） */
    dictType?: string;
    /** 是否禁用（字段权限 readonly 时由表单引擎注入） */
    disabled?: boolean;
    /** 初始值 */
    modelValue?: Array<number | string> | null | number | string;
    /** 是否多选 */
    multiple?: boolean;
    /** 占位提示 */
    placeholder?: string;
  }>(),
  {
    dictType: '',
    disabled: false,
    modelValue: undefined,
    multiple: false,
    placeholder: '请选择',
  },
);

const emit = defineEmits<{
  'update:modelValue': [
    value: Array<number | string> | number | string | undefined,
  ];
}>();

/** 字典项（store 内为响应式数组，字典加载完成后自动刷新） */
const options = computed(() =>
  props.dictType
    ? getDictOptions(props.dictType).map((item) => ({
        label: item.label,
        value: item.value,
      }))
    : [],
);

function onChange(value: unknown) {
  emit(
    'update:modelValue',
    value as Array<number | string> | number | string | undefined,
  );
}
</script>

<template>
  <Select
    :disabled="disabled"
    :mode="multiple ? 'multiple' : undefined"
    :options="options"
    :placeholder="dictType ? placeholder : '未配置字典类型'"
    :value="modelValue ?? (multiple ? [] : undefined)"
    allow-clear
    show-search
    option-filter-prop="label"
    @update:value="onChange"
  />
</template>
