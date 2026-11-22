<script setup lang="ts">
import type { FormInstance } from 'antdv-next';

import { ref } from 'vue';

import { FormInput, FormSelect } from '@/components/global/form';
import { SearchButtonGroup } from '@/components/table';
import { tableSeachClass } from '@/components/vxe-table';
import { DictEnum } from '@/constants';
import { getDictOptions } from '@/utils/dict';
import { Card, Form, FormItem } from 'antdv-next';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

interface SearchParams {
  displayName?: string;
  modelKey?: string;
  status?: string;
}

const model = ref<SearchParams>({
  displayName: undefined,
  modelKey: undefined,
  status: undefined,
});

const formInstance = ref<FormInstance>();
const searchCollapsed = ref(false);

async function getValues() {
  return { ...model.value };
}

async function handleSubmit() {
  await formInstance.value?.validate();
  emit('submit', await getValues());
}

async function handleReset() {
  formInstance.value?.resetFields();
  emit('reset');
}

defineExpose({
  getValues,
  resetFields: () => formInstance.value?.resetFields(),
});
</script>

<template>
  <Card size="small">
    <Form
      ref="formInstance"
      :label-col="{ style: { width: '80px' } }"
      :model="model"
      @keydown.enter.prevent="handleSubmit"
    >
      <div :class="tableSeachClass">
        <template v-if="!searchCollapsed">
          <FormItem label="模型标识" name="modelKey">
            <FormInput v-model:value="model.modelKey" allow-clear />
          </FormItem>
          <FormItem label="展示名" name="displayName">
            <FormInput v-model:value="model.displayName" allow-clear />
          </FormItem>
          <FormItem label="状态" name="status">
            <FormSelect
              v-model:value="model.status"
              allow-clear
              :options="getDictOptions(DictEnum.SYS_NORMAL_DISABLE)"
            />
          </FormItem>
        </template>
        <div class="[grid-column-end:-1] flex items-baseline justify-end gap-4">
          <SearchButtonGroup
            v-model:collapsed="searchCollapsed"
            collapsible
            @reset="handleReset"
            @submit="handleSubmit"
          />
        </div>
      </div>
    </Form>
  </Card>
</template>
