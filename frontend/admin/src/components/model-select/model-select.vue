<script setup lang="ts">
import type { ModelOption, ModelPurpose, ModelSource } from './types';

import { computed, ref, watch } from 'vue';

import { aiModelTypeMeta } from '@/components/ai-model-type/model-type';
import { IconifyIcon } from '@mud/ui/icons';
import { useMudI18n } from '@mud/ui/locales';
import { Select } from 'antdv-next';

import { loadModelOptions } from './use-model-options';

/**
 * 通用模型选择器：统一各页面「选对话 / 向量 / 重排 / 视觉模型」的加载、搜索、
 * 停用标记、维度展示与「已选但不可用」占位。数据来源差异由 `use-model-options` 适配。
 */
const props = withDefaults(
  defineProps<{
    /** 是否可清空，默认 true */
    allowClear?: boolean;
    disabled?: boolean;
    /** 已选模型不在列表中时补一条「不可用」占位，避免编辑旧数据时显示空白 */
    keepUnavailable?: boolean;
    /** 外部加载态（如所在表单保存中） */
    loading?: boolean;
    /** 受控选项：传入后组件不再自行加载（供特殊页面复用） */
    options?: ModelOption[];
    placeholder?: string;
    /** 选择用途 */
    purpose: ModelPurpose;
    showSearch?: boolean;
    size?: 'large' | 'middle' | 'small';
    /** 数据来源，默认知识库域专用接口 */
    source?: ModelSource;
    /** 当前选中的 modelKey */
    value?: null | string;
  }>(),
  {
    allowClear: true,
    disabled: false,
    keepUnavailable: true,
    showSearch: true,
    source: 'knowledge',
  },
);

const emit = defineEmits<{
  change: [string | undefined];
  error: [unknown];
  loaded: [ModelOption[]];
  'update:value': [string | undefined];
}>();

/** 视觉模型用独立的「视觉识别」图标，与普通对话模型区分。 */
const VISION_MODEL_ICON = 'lucide:scan-search';

const { t } = useMudI18n();

const loadedOptions = ref<ModelOption[]>([]);
const innerLoading = ref(false);
/** 请求序号：purpose/source 快速切换时只采纳最新响应 */
let loadToken = 0;

async function reload() {
  if (props.options) {
    return;
  }
  const token = ++loadToken;
  innerLoading.value = true;
  try {
    const options = await loadModelOptions(props.purpose, props.source, t);
    if (token !== loadToken) {
      return;
    }
    loadedOptions.value = options;
    emit('loaded', options);
  } catch (error) {
    if (token !== loadToken) {
      return;
    }
    // 保留上一次成功结果，避免瞬时失败让下拉突然变空
    emit('error', error);
  } finally {
    if (token === loadToken) {
      innerLoading.value = false;
    }
  }
}

watch(
  () => [props.purpose, props.source, Boolean(props.options)],
  () => void reload(),
  { immediate: true },
);

const baseOptions = computed(() => props.options ?? loadedOptions.value);

const mergedOptions = computed<ModelOption[]>(() => {
  const list = [...baseOptions.value];
  const key = props.value;
  if (
    props.keepUnavailable &&
    key &&
    !list.some((item) => item.value === key)
  ) {
    list.push({
      disabled: true,
      label: t('pages.ai.common.modelUnavailable', { key }),
      value: key,
    });
  }
  return list;
});

const mergedLoading = computed(
  () => Boolean(props.loading) || innerLoading.value,
);

/** 各用途对应的选项图标：Vision 独立配置，其余复用模型类型元数据。 */
const purposeIcon = computed(() => {
  if (props.purpose === 'Vision') {
    return VISION_MODEL_ICON;
  }
  return aiModelTypeMeta(props.purpose).icon;
});

/** 仅字符串 label 才作为原生 title 提示，避免 VNode 被序列化成 [object Object]。 */
function labelTitle(label: unknown): string | undefined {
  return typeof label === 'string' ? label : undefined;
}

function handleChange(value: string | undefined) {
  emit('update:value', value);
  emit('change', value);
}
</script>

<template>
  <Select
    :value="value"
    :allow-clear="allowClear"
    :disabled="disabled"
    :loading="mergedLoading"
    :options="mergedOptions"
    :placeholder="placeholder"
    :show-search="showSearch"
    :size="size"
    option-filter-prop="label"
    @change="handleChange"
  >
    <template #optionRender="{ option }">
      <span class="inline-flex min-w-0 items-center gap-2">
        <IconifyIcon class="size-4 shrink-0" :icon="purposeIcon" />
        <span class="truncate" :title="labelTitle(option.label)"
          >{{ option.label }}
        </span>
      </span>
    </template>
    <template v-if="$slots.empty" #notFoundContent>
      <slot name="empty"></slot>
    </template>
  </Select>
</template>
