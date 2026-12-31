<!--
  人员/部门选择控件（运行期）：交互统一走 @mud/ui/business/selector 的 SelectorField
  （触发器 + 弹窗 + 水合 + 降级），本文件只负责把表单规则属性翻译成数据源与字段属性。

  存储值为办理人存储标识（用户为纯 id，部门为 dept:<id>），与流程办理人同一套语义。
-->
<script setup lang="ts">
import type { WorkflowHandlerType } from './handler-select-source';

import { computed, inject } from 'vue';

import { SelectorField } from '@mud/ui/business/selector';

import { workflowFormRuntimeKey } from '../form-runtime';
import { createHandlerSelectorSource } from './handler-select-source';

const props = withDefaults(
  defineProps<{
    /** 是否禁用（字段权限 readonly 时由表单引擎注入） */
    disabled?: boolean;
    /** 办理人类型（用户/部门），由表单规则固定 */
    handlerType?: string;
    /** 初始值（存储标识） */
    modelValue?: null | string | string[];
    /** 是否多选 */
    multiple?: boolean;
    /** 占位提示 */
    placeholder?: string;
    /** 弹窗标题；缺省取通用文案 */
    title?: string;
  }>(),
  {
    disabled: false,
    handlerType: '用户',
    modelValue: undefined,
    multiple: false,
    placeholder: '请选择',
    title: '',
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: string | string[] | undefined];
}>();

const formApi = inject(workflowFormRuntimeKey, null);

/** 仅允许两种办理人类型，避免规则被手工改成非法值后直接打到后端 */
const handlerType = computed<WorkflowHandlerType>(() =>
  props.handlerType === '部门' ? '部门' : '用户',
);

const source = computed(() =>
  createHandlerSelectorSource(formApi, handlerType.value),
);

function onChange(value: string | string[] | undefined) {
  emit('update:modelValue', value);
}
</script>

<template>
  <SelectorField
    :disabled="disabled"
    :mode="multiple ? 'multiple' : 'single'"
    :model-value="modelValue ?? (multiple ? [] : undefined)"
    :placeholder="placeholder"
    :source="source"
    :title="title"
    @update:model-value="onChange"
  />
</template>
