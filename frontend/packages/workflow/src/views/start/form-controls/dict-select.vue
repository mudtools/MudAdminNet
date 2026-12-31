<!--
  字典选择控件（运行期）：选项来自字典缓存（按 props.dictType 拉取并缓存），
  存储值为字典值；multiple=true 时提交值数组。
-->
<script setup lang="ts">
import type { WorkflowDictOption } from '../../../core/index.js';

import { inject, ref, watch } from 'vue';

import { Select } from 'antdv-next';

import { useAsyncGuard } from '../../composables/async-guard.js';
import { workflowFormRuntimeKey } from '../form-runtime';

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

/** 字典项由应用适配层缓存，加载完成后自动刷新当前选项 */
const options = ref<WorkflowDictOption[]>([]);
const loading = ref(false);
const formApi = inject(workflowFormRuntimeKey, null);
const guard = useAsyncGuard();

async function loadOptions() {
  const current = guard.next();
  options.value = [];
  loading.value = false;
  if (!props.dictType || !formApi) {
    return;
  }
  loading.value = true;
  try {
    const rows = await formApi.listDictOptions(props.dictType);
    if (guard.isCurrent(current)) {
      options.value = rows;
    }
  } catch {
    // 字典不可用时保持空选项；错误文案由请求层统一提示
    if (guard.isCurrent(current)) {
      options.value = [];
    }
  } finally {
    if (guard.isCurrent(current)) {
      loading.value = false;
    }
  }
}

watch(
  () => props.dictType,
  () => void loadOptions(),
  { immediate: true },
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
    :loading="loading"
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
