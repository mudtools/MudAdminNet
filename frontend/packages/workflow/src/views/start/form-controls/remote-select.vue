<!--
  远程选择控件（运行期）：选项由 /workflow/form/options/{sourceKey} 返回，
  前端只持有登记键，真实地址/凭据/出网策略全部留在服务端。
  存储值为服务端选项的 value（字符串）；multiple 时回传字符串数组。
-->
<script setup lang="ts">
import type { WorkflowRemoteOptionItem } from '../../../core/index.js';
import type { WorkflowFormRuntimeApi } from '../../api.js';

import { inject, onMounted, ref, watch } from 'vue';

import { Select } from 'antdv-next';

import { useAsyncGuard } from '../../composables/async-guard.js';
import { workflowFormRuntimeKey } from '../form-runtime';

const props = withDefaults(
  defineProps<{
    /** 是否允许清空（默认允许） */
    clearable?: boolean;
    /** 是否禁用（字段权限 readonly 时由表单引擎注入） */
    disabled?: boolean;
    /** 初始值 */
    modelValue?: null | string | string[];
    /** 是否多选 */
    multiple?: boolean;
    /** 占位提示 */
    placeholder?: string;
    /** 后台登记的远程数据源键 */
    sourceKey?: string;
  }>(),
  {
    clearable: true,
    disabled: false,
    modelValue: undefined,
    multiple: false,
    placeholder: '请选择',
    sourceKey: '',
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: string | string[] | undefined];
}>();

const SOURCE_KEY_PATTERN = /^[A-Za-z][A-Za-z0-9_-]{0,63}$/;

const options = ref<WorkflowRemoteOptionItem[]>([]);
const loading = ref(false);
const formApi = inject(workflowFormRuntimeKey, null);
const guard = useAsyncGuard();
const sourceKeysCache = new WeakMap<
  WorkflowFormRuntimeApi,
  Promise<Set<string>>
>();

async function loadSourceKeys() {
  if (!formApi) {
    throw new Error('未提供工作流远程选项能力');
  }
  let request = sourceKeysCache.get(formApi);
  if (!request) {
    request = formApi.listOptionSources().then((rows) => {
      const keys = new Set<string>();
      for (const row of rows ?? []) {
        const key = row?.sourceKey?.trim();
        if (key && SOURCE_KEY_PATTERN.test(key)) {
          keys.add(key);
        }
      }
      return keys;
    });
    sourceKeysCache.set(formApi, request);
    void request.catch(() => {
      if (sourceKeysCache.get(formApi) === request) {
        sourceKeysCache.delete(formApi);
      }
    });
  }
  return request;
}

function normalizeOptions(rows: unknown): WorkflowRemoteOptionItem[] {
  if (!Array.isArray(rows)) {
    return [];
  }
  const result: WorkflowRemoteOptionItem[] = [];
  for (const row of rows) {
    if (!row || typeof row !== 'object') {
      continue;
    }
    const record = row as Record<string, unknown>;
    const value = String(record.value ?? '');
    if (!value) {
      continue;
    }
    result.push({
      label: String(record.label ?? value),
      value,
    });
  }
  return result;
}

async function loadOptions() {
  const current = guard.next();
  options.value = [];
  loading.value = false;
  if (!formApi) {
    return;
  }
  const sourceKey = props.sourceKey.trim();
  if (!SOURCE_KEY_PATTERN.test(sourceKey)) {
    return;
  }
  loading.value = true;
  try {
    const registeredKeys = await loadSourceKeys();
    if (!guard.isCurrent(current) || !registeredKeys.has(sourceKey)) {
      return;
    }
    const rows = await formApi.listOptions(sourceKey);
    if (guard.isCurrent(current)) {
      options.value = normalizeOptions(rows);
    }
  } catch {
    // 数据源不可用时保持空选项；错误文案由请求层统一提示
    if (guard.isCurrent(current)) {
      options.value = [];
    }
  } finally {
    if (guard.isCurrent(current)) {
      loading.value = false;
    }
  }
}

function onChange(value: unknown) {
  if (props.multiple) {
    const values = Array.isArray(value)
      ? value.map((item) => String(item)).filter(Boolean)
      : [];
    emit('update:modelValue', values);
    return;
  }
  emit(
    'update:modelValue',
    value === null || value === undefined ? undefined : String(value),
  );
}

onMounted(loadOptions);
watch(
  () => props.sourceKey,
  () => void loadOptions(),
);
</script>

<template>
  <Select
    :allow-clear="clearable"
    :disabled="disabled"
    :loading="loading"
    :mode="multiple ? 'multiple' : undefined"
    :options="options"
    :placeholder="
      SOURCE_KEY_PATTERN.test(sourceKey) ? placeholder : '未配置数据源'
    "
    :value="modelValue ?? (multiple ? [] : undefined)"
    option-filter-prop="label"
    show-search
    @update:value="onChange"
  />
</template>
