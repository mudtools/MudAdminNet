<script setup lang="ts">
import type { FormInstance } from 'antdv-next';

import type { ComponentPublicInstance } from 'vue';

import type {
  SearchField,
  SearchFormInstance,
  SearchKeywordConfig,
  SearchValues,
} from './search-form.types';

import {
  computed,
  nextTick,
  onBeforeUnmount,
  reactive,
  ref,
  useId,
  watch,
} from 'vue';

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
    /** 高级筛选展示方式：inline 行内展开；popover 首行下方浮层弹出 */
    advancedMode?: 'inline' | 'popover';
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
    advancedMode: 'inline',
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
  submit: [values: SearchValues];
}>();

const { t: $t } = useI18n();
const resolveDictOptions = useDictOptionsResolver();
const formRef = ref<FormInstance>();
const rootRef = ref<ComponentPublicInstance | HTMLElement | null>(null);
const panelRef = ref<HTMLElement | null>(null);
const panelId = useId();
const collapsed = ref(!props.defaultExpanded);
const isPopover = computed(() => props.advancedMode === 'popover');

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

function hasFilterValue(value: unknown): boolean {
  if (value === null || value === undefined) {
    return false;
  }
  if (typeof value === 'string') {
    return value.trim() !== '';
  }
  if (Array.isArray(value)) {
    return value.length > 0;
  }
  return true;
}

/** 收起状态下仍然生效的高级筛选条件数（不含常驻字段） */
const activeAdvancedCount = computed(
  () =>
    props.fields.filter(
      (field) => !field.alwaysVisible && hasFilterValue(model[field.name]),
    ).length,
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
  if (isPopover.value) {
    collapsed.value = true;
  }
}

function handleReset() {
  resetFields();
  emit('reset');
}

/** 点击这些 antd 浮层内部（如日期/下拉面板）不应关闭筛选浮层 */
const POPOVER_IGNORE_SELECTOR =
  '.ant-picker-dropdown, .ant-select-dropdown, .ant-dropdown, .ant-popover';

function resolveRootElement(): Element | null {
  const root = rootRef.value;
  if (!root) {
    return null;
  }
  if (root instanceof HTMLElement) {
    return root;
  }
  return root.$el instanceof HTMLElement ? root.$el : null;
}

function shouldKeepOpen(target: EventTarget | null): boolean {
  if (!(target instanceof Node)) {
    return false;
  }
  if (resolveRootElement()?.contains(target)) {
    return true;
  }
  const element = target instanceof Element ? target : target.parentElement;
  return Boolean(element?.closest(POPOVER_IGNORE_SELECTOR));
}

function handlePointerDown(event: PointerEvent) {
  if (!shouldKeepOpen(event.target)) {
    collapsed.value = true;
  }
}

function focusToggleButton() {
  resolveRootElement()
    ?.querySelector<HTMLElement>('[data-search-toggle]')
    ?.focus();
}

function focusFirstAdvancedField() {
  panelRef.value
    ?.querySelector<HTMLElement>('input:not([type="hidden"]), textarea, select')
    ?.focus();
}

function handleKeydown(event: KeyboardEvent) {
  if (event.key !== 'Escape') {
    return;
  }
  const shouldRestoreFocus = Boolean(
    resolveRootElement()?.contains(document.activeElement),
  );
  collapsed.value = true;
  if (shouldRestoreFocus) {
    void nextTick(focusToggleButton);
  }
}

function removePopoverListeners() {
  document.removeEventListener('pointerdown', handlePointerDown, true);
  document.removeEventListener('keydown', handleKeydown);
}

watch(
  () => isPopover.value && !collapsed.value,
  (popoverOpen, wasPopoverOpen) => {
    removePopoverListeners();
    if (popoverOpen) {
      document.addEventListener('pointerdown', handlePointerDown, true);
      document.addEventListener('keydown', handleKeydown);
      if (wasPopoverOpen === false) {
        void nextTick(focusFirstAdvancedField);
      }
    }
  },
  { immediate: true },
);

onBeforeUnmount(removePopoverListeners);

defineExpose<SearchFormInstance>({
  getValues,
  resetFields,
  setValues,
  validate,
});
</script>

<template>
  <component
    :is="variant === 'card' ? Card : 'div'"
    ref="rootRef"
    v-bind="cardProps"
    :class="{ 'search-form-popover': isPopover }"
  >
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
            :active-count="activeAdvancedCount"
            class="shrink-0"
            :collapsible="canCollapse"
            :panel-id="panelId"
            @reset="handleReset"
            @submit="handleSubmit"
          />
        </div>
      </div>
      <!-- 高级筛选：默认收起；popover 模式挂在首行下方浮层展示 -->
      <div
        v-show="!collapsed"
        :id="panelId"
        ref="panelRef"
        :class="[tableSeachClass, { 'search-advanced--popover': isPopover }]"
        class="search-advanced"
      >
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
.search-form-popover {
  position: relative;
}

/* 展开的高级筛选：与首行之间留出间距并加一条浅色分隔线 */
.search-advanced {
  padding-top: 16px;
  margin-top: 16px;
  border-top: 1px solid var(--ant-color-border-secondary);
}

/* 浮层模式：挂在首行下方，右对齐，不改变页面/页头高度 */
.search-advanced--popover {
  position: absolute;
  top: calc(100% + 8px);
  right: 0;
  z-index: 100;
  grid-template-columns: minmax(0, 1fr);
  width: 380px;
  max-width: calc(100vw - 32px);
  padding: 16px;
  margin-top: 0;
  background: var(--ant-color-bg-elevated, var(--ant-color-bg-container));
  border: 1px solid var(--ant-color-border-secondary);
  border-radius: 8px;
  box-shadow:
    0 6px 16px 0 rgb(0 0 0 / 8%),
    0 3px 6px -4px rgb(0 0 0 / 12%),
    0 9px 28px 8px rgb(0 0 0 / 5%);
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
