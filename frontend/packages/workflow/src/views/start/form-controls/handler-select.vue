<!--
  人员/部门选择控件（运行期）：选项由 /workflow/designer/handler-result 远程检索，
  已选但不在当前结果页的标识用 /workflow/designer/handler-feedback 回显名称。
  存储值为办理人存储标识（用户为纯 id，部门为 dept:<id>），与流程办理人同一套语义。
-->
<script setup lang="ts">
import type { WorkflowHandlerInfo } from '../../../core/index.js';

import { inject, onBeforeUnmount, onMounted, ref, watch } from 'vue';

import { Select } from 'antdv-next';

import { workflowFormRuntimeKey } from '../form-runtime';

interface OptionItem {
  label: string;
  value: string;
}

const props = withDefaults(
  defineProps<{
    /** 是否禁用（字段权限 readonly 时由表单引擎注入） */
    disabled?: boolean;
    /** 办理人类型（用户/部门） */
    handlerType?: string;
    /** 初始值（存储标识） */
    modelValue?: null | string | string[];
    /** 是否多选 */
    multiple?: boolean;
    /** 占位提示 */
    placeholder?: string;
  }>(),
  {
    disabled: false,
    handlerType: '用户',
    modelValue: undefined,
    multiple: false,
    placeholder: '请选择',
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: string | string[] | undefined];
}>();

const options = ref<OptionItem[]>([]);
const loading = ref(false);
const formApi = inject(workflowFormRuntimeKey, null);
let requestSeq = 0;
let searchTimer: ReturnType<typeof setTimeout> | undefined;

/** 已选标识（单值宽容为字符串） */
function selectedIds(): string[] {
  const value = props.modelValue;
  if (Array.isArray(value)) {
    return value.map((item) => String(item)).filter(Boolean);
  }
  return value === null || value === undefined || value === ''
    ? []
    : [String(value)];
}

/** 合并选项：保留已有项，按存储标识去重 */
function mergeOptions(rows: WorkflowHandlerInfo[]) {
  const next = [...options.value];
  for (const row of rows) {
    if (!row.storageId || next.some((item) => item.value === row.storageId)) {
      continue;
    }
    next.push({
      label: row.handlerName || row.handlerCode || row.storageId,
      value: row.storageId,
    });
  }
  options.value = next;
}

/** 远程检索（丢弃过期响应，避免快速输入时结果乱序） */
async function loadOptions(keyword: string) {
  const current = ++requestSeq;
  loading.value = true;
  try {
    if (!formApi) {
      throw new Error('未提供工作流办理人查询能力');
    }
    const rows = await formApi.searchHandlers({
      // 仅允许两种办理人类型，避免规则被手工改成非法值后直接打到后端
      handlerType: props.handlerType === '部门' ? '部门' : '用户',
      handlerName: keyword.trim() || undefined,
      pageNum: 1,
      pageSize: 20,
    });
    if (current === requestSeq) {
      mergeOptions(rows);
    }
  } finally {
    if (current === requestSeq) {
      loading.value = false;
    }
  }
}

/** 已选值不在选项内时回显名称（编辑/只读回填） */
async function ensureLabels() {
  const missing = selectedIds().filter(
    (id) => !options.value.some((item) => item.value === id),
  );
  if (missing.length === 0) {
    return;
  }
  if (!formApi) {
    return;
  }
  const rows = await formApi.resolveHandlers(missing);
  mergeOptions(rows);
}

function onSearch(keyword: string) {
  clearTimeout(searchTimer);
  searchTimer = setTimeout(() => void loadOptions(keyword), 300);
}

function onChange(value: unknown) {
  emit('update:modelValue', value as string | string[] | undefined);
}

onMounted(async () => {
  await loadOptions('');
  await ensureLabels();
});

watch(
  () => props.modelValue,
  () => void ensureLabels(),
);

onBeforeUnmount(() => clearTimeout(searchTimer));
</script>

<template>
  <Select
    :disabled="disabled"
    :filter-option="false"
    :loading="loading"
    :mode="multiple ? 'multiple' : undefined"
    :options="options"
    :placeholder="placeholder"
    :value="modelValue ?? (multiple ? [] : undefined)"
    allow-clear
    show-search
    @search="onSearch"
    @update:value="onChange"
  />
</template>
