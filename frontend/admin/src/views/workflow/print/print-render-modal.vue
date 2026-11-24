<script setup lang="ts">
import type { FlowFormDataVo } from '@/api/workflow/form-data/model';
import type { FlowPrintTemplate } from '@/api/workflow/print/model';

import { computed, ref } from 'vue';

import { flowFormDataList } from '@/api/workflow/form-data';
import { flowPrintTemplateRender } from '@/api/workflow/print';
import { useVbenModal } from '@/components';
import { FormSelect as Select } from '@/components/global/form';
import { downloadByData } from '@/utils/file/download';
import { useDebounceFn } from '@vueuse/core';
import { Form, FormItem, RadioGroup } from 'antdv-next';

import { outputFormatOptions } from './data';

const template = ref<FlowPrintTemplate>();
const dataId = ref<string>();
const outputFormat = ref<'DOCX' | 'PDF'>('PDF');
const options = ref<{ label: string; value: string }[]>([]);
const records = ref<Record<string, FlowFormDataVo>>({});
const recordsLoading = ref(false);

const title = computed(() =>
  template.value ? `打印 - ${template.value.name}` : '打印',
);

/** DOCX 仅 Word 引擎支持 */
const formats = computed(() =>
  template.value?.engine === 'WORD'
    ? outputFormatOptions
    : outputFormatOptions.filter((item) => item.value === 'PDF'),
);

const [BasicModal, modalApi] = useVbenModal({
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData() as { template: FlowPrintTemplate };
    template.value = data.template;
    dataId.value = undefined;
    outputFormat.value = 'PDF';
    options.value = [];
    records.value = {};
    await loadRecords();
  },
});

async function loadRecords(keyword?: string) {
  if (!template.value) {
    return;
  }
  recordsLoading.value = true;
  try {
    const result = await flowFormDataList(template.value.formId, {
      pageNum: 1,
      pageSize: 20,
      keyword,
    });
    const list = result.rows ?? [];
    records.value = Object.fromEntries(
      list.map((item) => [String(item.id), item]),
    );
    options.value = list.map((item) => ({
      label: item.businessTitle
        ? `${item.businessId} · ${item.businessTitle}`
        : item.businessId,
      value: String(item.id),
    }));
  } finally {
    recordsLoading.value = false;
  }
}

const searchRecords = useDebounceFn((keyword: string) => {
  void loadRecords(keyword.trim() || undefined);
}, 300);

async function handleConfirm() {
  if (!template.value) {
    return;
  }
  if (!dataId.value) {
    window.message.warning('请选择要打印的单据');
    return;
  }
  modalApi.setState({ confirmLoading: true });
  try {
    const format = outputFormat.value;
    const blob = await flowPrintTemplateRender(template.value.id, {
      dataId: dataId.value,
      outputFormat: format,
    });
    const record = records.value[dataId.value];
    const baseName = record?.businessId || dataId.value;
    const extension = format === 'DOCX' ? 'docx' : 'pdf';
    downloadByData(
      blob,
      `${template.value.name}-${baseName}.${extension}`,
      format === 'DOCX'
        ? 'application/vnd.openxmlformats-officedocument.wordprocessingml.document'
        : 'application/pdf',
    );
    window.message.success('打印文件已生成');
    await modalApi.close();
  } finally {
    modalApi.setState({ confirmLoading: false });
  }
}
</script>

<template>
  <BasicModal :title="title" width="620">
    <Form :label-col="{ style: { width: '100px' } }">
      <FormItem label="选择单据">
        <Select
          v-model:value="dataId"
          allow-clear
          show-search
          class="w-full"
          :filter-option="false"
          :loading="recordsLoading"
          :options="options"
          placeholder="输入业务单号/单据标题搜索"
          @search="searchRecords"
        />
      </FormItem>
      <FormItem label="输出格式">
        <RadioGroup
          v-model:value="outputFormat"
          button-style="solid"
          option-type="button"
          :options="formats"
        />
      </FormItem>
    </Form>
    <div v-if="template?.fieldMapping" class="text-muted-foreground text-xs">
      模板占位符经字段映射从单据数据取值；内置字段 businessId / businessTitle /
      instanceId 可直接使用。
    </div>
  </BasicModal>
</template>
