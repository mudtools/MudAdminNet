<script setup lang="ts">
import type { FormInstance } from 'antdv-next';

import type { SearchField, SearchFormInstance } from './search-form.types';

import { computed, reactive, ref, watch } from 'vue';

import {
  FormInput,
  FormInputNumber,
  FormSelect,
} from '@/components/global/form';
import { tableSeachClass } from '@/components/vxe-table';
import { getDictOptions } from '@/utils/dict';
import { Card, DateRangePicker, Form, FormItem } from 'antdv-next';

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
    /** 折叠时保留的字段数量（从第一个字段开始） */
    collapsedCount?: number;
    /** 字段声明 */
    fields: SearchField[];
    /** 标签宽度（px） */
    labelWidth?: number;
    /** card 渲染 Card 外壳；plain 用于 Modal 或已在白卡片内的场景 */
    variant?: 'card' | 'plain';
  }>(),
  {
    collapsedCount: 1,
    labelWidth: 80,
    variant: 'card',
  },
);

const emit = defineEmits<{
  reset: [];
  submit: [values: Record<string, any>];
}>();

const formRef = ref<FormInstance>();
const collapsed = ref(false);
const model = reactive<Record<string, any>>(createSearchModel(props.fields));

watch(
  () => props.fields,
  (fields) => syncSearchModel(model, fields),
  { immediate: true },
);

/** 折叠时可隐藏的字段数量 */
const hiddenCount = computed(
  () =>
    props.fields.filter(
      (field, index) => !field.alwaysVisible && index >= props.collapsedCount,
    ).length,
);

/** 至少有两个可隐藏字段时才提供折叠按钮，避免无意义的收起 */
const canCollapse = computed(() => hiddenCount.value >= 2);

watch(canCollapse, (value) => {
  if (!value) {
    collapsed.value = false;
  }
});

const visibleFields = computed(() => {
  if (!collapsed.value) {
    return props.fields;
  }
  return props.fields.filter(
    (field, index) => field.alwaysVisible || index < props.collapsedCount,
  );
});

const cardProps = computed(() =>
  props.variant === 'card' ? { size: 'small' } : {},
);

function selectOptions(field: SearchField) {
  if (field.options) {
    return field.options;
  }
  return field.dict ? getDictOptions(field.dict) : [];
}

function getValues() {
  return buildSearchValues(props.fields, model);
}

function setValues(values: Record<string, any>) {
  for (const field of props.fields) {
    if (field.name in values) {
      model[field.name] = values[field.name];
    }
  }
}

function resetFields() {
  formRef.value?.resetFields();
  resetSearchModel(model, props.fields);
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
      <div :class="tableSeachClass">
        <FormItem
          v-for="field in visibleFields"
          :key="field.name"
          :label="field.label"
          :name="field.name"
        >
          <FormInput
            v-if="field.type === 'input' || !field.type"
            v-model:value="model[field.name]"
            :allow-clear="field.allowClear ?? true"
            :placeholder="field.placeholder"
          />
          <FormSelect
            v-else-if="field.type === 'select'"
            v-model:value="model[field.name]"
            :allow-clear="field.allowClear ?? true"
            :options="selectOptions(field)"
            :placeholder="field.placeholder"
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
        <!-- [grid-column-end:-1] 始终定位到最后一列，justify-self-end 靠右对齐 -->
        <div class="[grid-column-end:-1] flex items-baseline justify-end gap-4">
          <SearchButtonGroup
            v-model:collapsed="collapsed"
            :collapsible="canCollapse"
            @reset="handleReset"
            @submit="handleSubmit"
          />
        </div>
      </div>
    </Form>
  </component>
</template>
