<!--
  远程选择控件（运行期）：选项由 /workflow/form/options/{sourceKey} 返回，
  前端只持有登记键，真实地址/凭据/出网策略全部留在服务端。
  存储值为服务端选项的 value（字符串），不允许多选。
-->
<script setup lang="ts">
import type { RemoteOptionItem } from '@/api/workflow/form/model';

import { onMounted, ref, watch } from 'vue';

import { flowFormOptions, flowFormOptionSources } from '@/api/workflow/form';
import { Select } from 'antdv-next';

const props = withDefaults(
  defineProps<{
    /** 是否允许清空（默认允许） */
    clearable?: boolean;
    /** 是否禁用（字段权限 readonly 时由表单引擎注入） */
    disabled?: boolean;
    /** 初始值 */
    modelValue?: null | string;
    /** 占位提示 */
    placeholder?: string;
    /** 后台登记的远程数据源键 */
    sourceKey?: string;
  }>(),
  {
    clearable: true,
    disabled: false,
    modelValue: undefined,
    placeholder: '请选择',
    sourceKey: '',
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: string | undefined];
}>();

const SOURCE_KEY_PATTERN = /^[A-Za-z][A-Za-z0-9_-]{0,63}$/;

const options = ref<RemoteOptionItem[]>([]);
const loading = ref(false);
let requestSeq = 0;
let sourceKeysRequest: Promise<Set<string>> | undefined;
const sourceKeys = new Set<string>();

async function loadSourceKeys() {
  if (!sourceKeysRequest) {
    sourceKeysRequest = flowFormOptionSources().then((rows) => {
      sourceKeys.clear();
      for (const row of rows ?? []) {
        const key = row?.sourceKey?.trim();
        if (key && SOURCE_KEY_PATTERN.test(key)) {
          sourceKeys.add(key);
        }
      }
      return sourceKeys;
    });
    void sourceKeysRequest.catch(() => {
      sourceKeys.clear();
      sourceKeysRequest = undefined;
    });
  }
  return sourceKeysRequest;
}

function normalizeOptions(rows: unknown): RemoteOptionItem[] {
  if (!Array.isArray(rows)) {
    return [];
  }
  const result: RemoteOptionItem[] = [];
  for (const row of rows) {
    const value = String((row as RemoteOptionItem)?.value ?? '');
    if (!value) {
      continue;
    }
    result.push({
      label: String((row as RemoteOptionItem)?.label ?? value),
      value,
    });
  }
  return result;
}

async function loadOptions() {
  const current = ++requestSeq;
  options.value = [];
  loading.value = false;
  const sourceKey = props.sourceKey.trim();
  if (!SOURCE_KEY_PATTERN.test(sourceKey)) {
    return;
  }
  loading.value = true;
  try {
    const registeredKeys = await loadSourceKeys();
    if (current !== requestSeq || !registeredKeys.has(sourceKey)) {
      return;
    }
    const rows = await flowFormOptions(sourceKey);
    if (current === requestSeq) {
      options.value = normalizeOptions(rows);
    }
  } catch {
    // 数据源不可用时保持空选项；错误文案由请求层统一提示
    if (current === requestSeq) {
      options.value = [];
    }
  } finally {
    if (current === requestSeq) {
      loading.value = false;
    }
  }
}

function onChange(value: unknown) {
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
    :options="options"
    :placeholder="
      SOURCE_KEY_PATTERN.test(sourceKey) ? placeholder : '未配置数据源'
    "
    :value="modelValue ?? undefined"
    option-filter-prop="label"
    show-search
    @update:value="onChange"
  />
</template>
