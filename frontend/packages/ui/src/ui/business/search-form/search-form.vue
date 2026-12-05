<script setup lang="ts">
import type { FormInstance } from 'antdv-next';

import type {
  SearchField,
  SearchFormInstance,
  SearchKeywordConfig,
} from './search-form.types';

import { computed, reactive, ref, watch } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Card, DateRangePicker, Form, FormItem } from 'antdv-next';

import { FormInput, FormInputNumber, FormSelect } from '../form-controls';
import { tableSeachClass } from '../styles';
import { useDictOptionsResolver } from './dict-resolver';
import SearchButtonGroup from './search-button-group.vue';
import {
  buildSearchValues,
  createSearchModel,
  resetSearchModel,
  syncSearchModel,
} from './search-form.utils';

defineOptions({
  name: 'SearchForm',
});

const props = withDefaults(
  defineProps<{
    /** 紧凑模式：隐藏关键词标签并收窄输入框，用于窄分栏容器 */
    compact?: boolean;
    /** 高级筛选默认是否展开，默认收起 */
    defaultExpanded?: boolean;
    /** 高级筛选字段声明（默认收起，点击“展开”后显示） */
    fields: SearchField[];
    /** 通用关键词查询配置；false 关闭关键词输入 */
    keyword?: false | SearchKeywordConfig;
    /** 标签宽度（px） */
    labelWidth?: number;
    /** card 渲染 Card 外壳；plain 用于 Modal 或已在白卡片内的场景 */
    variant?: 'card' | 'plain';
  }>(),
  {
    compact: false,
    labelWidth: 80,
    variant: 'card',
    // union 含 false 时规则会误判默认值类型，这里显式声明对象默认值
    // eslint-disable-next-line vue/require-valid-default-prop
    keyword: () => ({}),
    defaultExpanded: false,
  },
);

const emit = defineEmits<{
  reset: [];
  submit: [values: Record<string, any>];
}>();

const { t: $t } = useI18n();
const resolveDictOptions = useDictOptionsResolver();
const formRef = ref<FormInstance>();
const collapsed = ref(!props.defaultExpanded);

/** 关键词字段：始终展示在首行右侧，单独于高级筛选项 */
const keywordField = computed<null | SearchField>(() => {
  const keyword = props.keyword;
  if (keyword === false) {
    return null;
  }
  return {
    allowClear: true,
    defaultValue: keyword.defaultValue,
    label: keyword.label ? $t(keyword.label) : $t('pages.common.keyword'),
    name: keyword.name ?? 'keyword',
    placeholder: keyword.placeholder
      ? $t(keyword.placeholder)
      : $t('pages.common.keywordPlaceholder'),
    type: 'input',
  };
});

/** 参与取值/重置的全部字段 = 关键词 + 高级筛选 */
const allFields = computed<SearchField[]>(() =>
  keywordField.value ? [keywordField.value, ...props.fields] : props.fields,
);

const model = reactive<Record<string, any>>(createSearchModel(allFields.value));

watch(
  () => allFields.value,
  (fields) => syncSearchModel(model, fields),
  { immediate: true },
);

/** 高级筛选字段全部收起，alwaysVisible 字段除外 */
const visibleFields = computed(() =>
  collapsed.value
    ? props.fields.filter((field) => field.alwaysVisible)
    : props.fields,
);

const canCollapse = computed(() => props.fields.length > 0);

const cardProps = computed(() =>
  props.variant === 'card' ? { size: 'small' } : {},
);

/** 字段标签/占位符支持直接写 i18n key，运行时统一翻译（缺词条原样返回）。 */
function translateText(value?: string) {
  return value ? $t(value) : undefined;
}

function selectOptions(field: SearchField) {
  const options =
    field.options ?? (field.dict ? resolveDictOptions(field.dict) : []);
  return options.map((option) => ({ ...option, label: $t(option.label) }));
}

function getValues() {
  return buildSearchValues(allFields.value, model);
}

function setValues(values: Record<string, any>) {
  for (const field of allFields.value) {
    if (field.name in values) {
      model[field.name] = values[field.name];
    }
  }
}

function resetFields() {
  formRef.value?.resetFields();
  resetSearchModel(model, allFields.value);
}

async function validate() {
  await formRef.value?.validate();
}

async function handleSubmit() {
  try {
    await validate();
  } catch {
    return;
  }
  emit('submit', getValues());
}

function handleReset() {
  resetFields();
  emit('reset');
}

defineExpose<SearchFormInstance>({
  getValues,
  resetFields,
  setValues,
  validate,
});
</script>

<template>
  <component :is="variant === 'card' ? Card : 'div'" v-bind="cardProps">
    <Form
      ref="formRef"
      :label-col="{ style: { width: `${labelWidth}px` } }"
      :model="model"
      @keydown.enter.prevent="handleSubmit"
    >
      <!-- 首行：左侧常用工具，右侧关键词 + 查询/重置/展开 -->
      <div class="flex flex-wrap items-center justify-between gap-3">
        <div class="search-toolbar flex flex-wrap items-center gap-2">
          <slot name="toolbar"></slot>
        </div>
        <div class="ml-auto flex shrink-0 flex-nowrap items-center gap-2">
          <template v-if="keywordField">
            <span v-if="!compact" class="shrink-0 text-sm whitespace-nowrap">
              {{ keywordField.label }}
            </span>
            <!-- antd 输入框默认 width:100%，用定宽容器约束后再填满 -->
            <div :class="compact ? 'w-40' : 'w-60'" class="shrink-0">
              <FormInput
                v-model:value="model[keywordField.name]"
                :allow-clear="keywordField.allowClear"
                :placeholder="keywordField.placeholder"
              />
            </div>
          </template>
          <SearchButtonGroup
            v-model:collapsed="collapsed"
            class="shrink-0"
            :collapsible="canCollapse"
            @reset="handleReset"
            @submit="handleSubmit"
          />
        </div>
      </div>
      <!-- 高级筛选：默认收起；展开时与首行之间加浅色分隔线 -->
      <div v-show="!collapsed" :class="tableSeachClass" class="search-advanced">
        <FormItem
          v-for="field in visibleFields"
          :key="field.name"
          :label="$t(field.label)"
          :name="field.name"
        >
          <FormInput
            v-if="field.type === 'input' || !field.type"
            v-model:value="model[field.name]"
            :allow-clear="field.allowClear ?? true"
            :placeholder="translateText(field.placeholder)"
          />
          <FormSelect
            v-else-if="field.type === 'select'"
            v-model:value="model[field.name]"
            :allow-clear="field.allowClear ?? true"
            :options="selectOptions(field)"
            :placeholder="translateText(field.placeholder)"
          />
          <DateRangePicker
            v-else-if="field.type === 'dateRange'"
            v-model:value="model[field.name]"
            :allow-clear="field.allowClear ?? true"
          />
          <FormInputNumber
            v-else-if="field.type === 'number'"
            v-model:value="model[field.name]"
            :allow-clear="field.allowClear ?? true"
            :min="field.min"
          />
          <slot
            v-else
            :field="field"
            :model="model"
            :name="field.slot ?? `field-${field.name}`"
          />
        </FormItem>
      </div>
    </Form>
  </component>
</template>

<style scoped>
/* 展开的高级筛选：与首行之间留出间距并加一条浅色分隔线 */
.search-advanced {
  padding-top: 16px;
  margin-top: 16px;
  border-top: 1px solid var(--ant-color-border-secondary);
}

/* 搜索栏左侧工具区：把默认描边按钮降级为轻量文本按钮，
   减少与右侧查询控件的视觉竞争，仅保留主操作（实心按钮）的强调。 */
.search-toolbar :deep(.ant-btn-variant-outlined) {
  background-color: transparent;
  border-color: transparent;
  box-shadow: none;
}

.search-toolbar :deep(.ant-btn-variant-outlined:not(:disabled):hover) {
  background-color: var(--ant-color-fill-tertiary);
  border-color: transparent;
}

.search-toolbar
  :deep(
    .ant-btn-variant-outlined.ant-btn-color-dangerous:not(:disabled):hover
  ) {
  background-color: var(--ant-color-error-bg);
}

/* 批量删除等危险操作统一为红色文本按钮，避免与主操作抢视觉焦点 */
.search-toolbar :deep(.ant-btn-variant-solid.ant-btn-color-dangerous) {
  color: var(--ant-color-error);
  background-color: transparent;
  border-color: transparent;
  box-shadow: none;
}

.search-toolbar
  :deep(.ant-btn-variant-solid.ant-btn-color-dangerous:not(:disabled):hover) {
  color: var(--ant-color-error);
  background-color: var(--ant-color-error-bg);
}

.search-toolbar :deep(.ant-btn-variant-solid.ant-btn-color-dangerous:disabled) {
  color: var(--ant-color-text-disabled);
}
</style>
