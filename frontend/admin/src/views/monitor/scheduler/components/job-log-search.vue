<script setup lang="ts">
import type { FormInstance } from 'antdv-next';
import type { Dayjs } from 'dayjs';

import { ref } from 'vue';

import { FormInput, FormSelect } from '@/components/global/form';
import { SearchButtonGroup } from '@/components/table';
import { tableSeachClass } from '@/components/vxe-table';
import { DictEnum } from '@/constants';
import { toDayRangeParam } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { Card, DateRangePicker, Form, FormItem } from 'antdv-next';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

interface SearchParams {
  jobName?: string;
  jobGroup?: string;
  executorName?: string;
  status?: string;
  startTime?: [Dayjs, Dayjs];
}

const model = ref<SearchParams>({
  jobName: undefined,
  jobGroup: undefined,
  executorName: undefined,
  status: undefined,
  startTime: undefined,
});

const formInstance = ref<FormInstance>();
const searchCollapsed = ref(false);

function buildSearchParams(values: SearchParams) {
  const params: Record<string, any> = { ...values };
  if (params.startTime) {
    params.params = toDayRangeParam(params.startTime);
    Reflect.deleteProperty(params, 'startTime');
  }
  return params;
}

async function getValues() {
  return buildSearchParams(model.value);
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
  /** 外部带入任务名筛选（调度中心「任务」或「概览-失败 Top5」跳转） */
  setJobName: (value?: string) => {
    model.value.jobName = value;
  },
  resetFields: () => formInstance.value?.resetFields(),
});
</script>

<template>
  <Card size="small">
    <Form
      @keydown.enter.prevent="handleSubmit"
      ref="formInstance"
      :model="model"
      :label-col="{ style: { width: '80px' } }"
    >
      <div :class="tableSeachClass">
        <!-- 折叠后保留最常用的「任务名称」，避免折叠态搜索区完全空白 -->
        <FormItem label="任务名称" name="jobName">
          <FormInput v-model:value="model.jobName" allow-clear />
        </FormItem>
        <template v-if="!searchCollapsed">
          <FormItem label="任务分组" name="jobGroup">
            <FormInput
              v-model:value="model.jobGroup"
              allow-clear
              placeholder="精确匹配"
            />
          </FormItem>
          <FormItem label="执行器" name="executorName">
            <FormInput
              v-model:value="model.executorName"
              allow-clear
              placeholder="精确匹配"
            />
          </FormItem>
          <FormItem label="执行状态" name="status">
            <FormSelect
              allow-clear
              v-model:value="model.status"
              :options="getDictOptions(DictEnum.SYS_COMMON_STATUS)"
            />
          </FormItem>
          <FormItem label="开始时间" name="startTime">
            <DateRangePicker v-model:value="model.startTime" allow-clear />
          </FormItem>
        </template>
        <!-- [grid-column-end:-1] 始终定位到最后一列，justify-self-end 靠右对齐 -->
        <div class="[grid-column-end:-1] flex items-baseline justify-end gap-4">
          <SearchButtonGroup
            collapsible
            v-model:collapsed="searchCollapsed"
            @reset="handleReset"
            @submit="handleSubmit"
          />
        </div>
      </div>
    </Form>
  </Card>
</template>
