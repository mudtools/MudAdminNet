<script setup lang="ts">
import type { FlowFormDataVo } from '@/api/workflow/form-data/model';
import type { FlowPrintTemplate } from '@/api/workflow/print/model';

import { computed, ref } from 'vue';

import { flowFormVersions } from '@/api/workflow/form';
import { flowFormDataList } from '@/api/workflow/form-data';
import { flowPrintTemplateRender } from '@/api/workflow/print';
import { useVbenModal } from '@/components';
import { FormSelect as Select } from '@/components/global/form';
import { downloadByData } from '@/utils/file/download';
import { useDebounceFn } from '@vueuse/core';
import { Alert, Button, Form, FormItem, RadioGroup } from 'antdv-next';

import { outputFormatOptions } from './data';

const template = ref<FlowPrintTemplate>();
const dataId = ref<string>();
const outputFormat = ref<'DOCX' | 'PDF'>('PDF');
const options = ref<{ label: string; value: string }[]>([]);
const records = ref<Record<string, FlowFormDataVo>>({});
const recordsLoading = ref(false);
const recordsError = ref('');
const templateVersion = ref<string>();
let recordsRequestSeq = 0;

/** 单据接口仅暴露展示版本，先按模板 formVersionId 解析版本，再逐单复核。 */
function matchesTemplateVersion(
  record: FlowFormDataVo,
  current: FlowPrintTemplate,
  boundVersion = templateVersion.value,
) {
  return (
    Boolean(boundVersion) &&
    String(record.formId) === String(current.formId) &&
    String(record.formVersion ?? '') === boundVersion
  );
}

const title = computed(() =>
  template.value ? `打印 - ${template.value.name}` : '打印',
);

const formats = computed(() =>
  template.value?.engine === 'WORD'
    ? outputFormatOptions
    : outputFormatOptions.filter((item) => item.value === 'PDF'),
);

const [BasicModal, modalApi] = useVbenModal({
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      ++recordsRequestSeq;
      recordsLoading.value = false;
      return null;
    }
    const data = modalApi.getData() as { template: FlowPrintTemplate };
    template.value = data.template;
    await loadRecords();
  },
});

async function loadRecords(keyword?: string) {
  const currentTemplate = template.value;
  const current = ++recordsRequestSeq;
  records.value = {};
  options.value = [];
  dataId.value = undefined;
  templateVersion.value = undefined;
  recordsError.value = '';
  if (!currentTemplate) {
    recordsLoading.value = false;
    return;
  }
  recordsLoading.value = true;
  try {
    const pageSize = 100;
    const [result, versions] = await Promise.all([
      flowFormDataList(currentTemplate.formId, {
        pageNum: 1,
        pageSize,
        keyword,
      }),
      flowFormVersions(currentTemplate.formId),
    ]);
    const boundVersion = versions.find(
      (item) => String(item.id) === String(currentTemplate.formVersionId),
    )?.version;
    templateVersion.value = boundVersion ?? undefined;
    if (!boundVersion) {
      recordsError.value = '模板绑定的表单版本不存在，无法打印';
      return;
    }

    // 后端没有 formVersionId 过滤参数，必须聚合所有页后再按固化版本筛选。
    const byId = new Map<string, FlowFormDataVo>();
    let rawCount = 0;
    let pageNum = 1;
    let rows = result.rows ?? [];
    while (rows.length > 0) {
      for (const row of rows) {
        byId.set(String(row.id), row);
      }
      rawCount += rows.length;
      if (rawCount >= result.total) {
        break;
      }
      pageNum += 1;
      const next = await flowFormDataList(currentTemplate.formId, {
        pageNum,
        pageSize,
        keyword,
      });
      if (current !== recordsRequestSeq) {
        return;
      }
      rows = next.rows ?? [];
      result.total = next.total;
    }
    if (current !== recordsRequestSeq) {
      return;
    }
    const list = [...byId.values()].filter((item) =>
      matchesTemplateVersion(item, currentTemplate, boundVersion),
    );
    records.value = Object.fromEntries(
      list.map((item) => [String(item.id), item]),
    );
    options.value = list.map((item) => ({
      label: item.businessTitle
        ? `${item.businessId} · ${item.businessTitle}`
        : item.businessId,
      value: String(item.id),
    }));
  } catch (error) {
    if (current === recordsRequestSeq) {
      recordsError.value =
        error instanceof Error ? error.message : '可打印单据加载失败';
    }
  } finally {
    if (current === recordsRequestSeq) {
      recordsLoading.value = false;
    }
  }
}

const searchRecords = useDebounceFn((keyword: string) => {
  void loadRecords(keyword.trim() || undefined);
}, 300);

async function handleConfirm() {
  if (!template.value) {
    return;
  }
  const currentTemplate = template.value;
  const selectedDataId = dataId.value;
  const record = selectedDataId ? records.value[selectedDataId] : undefined;
  if (!selectedDataId || !record) {
    window.message.warning('请选择要打印的单据');
    return;
  }
  if (!matchesTemplateVersion(record, currentTemplate)) {
    dataId.value = undefined;
    window.message.warning('所选单据不属于模板绑定的表单版本，请重新选择');
    return;
  }
  modalApi.setState({ confirmLoading: true });
  try {
    const format = outputFormat.value;
    const blob = await flowPrintTemplateRender(currentTemplate.id, {
      dataId: selectedDataId,
      outputFormat: format,
    });
    const baseName = record.businessId || selectedDataId;
    const extension = format === 'DOCX' ? 'docx' : 'pdf';
    downloadByData(
      blob,
      `${currentTemplate.name}-${baseName}.${extension}`,
      format === 'DOCX'
        ? 'application/vnd.openxmlformats-officedocument.wordprocessingml.document'
        : 'application/pdf',
    );
    window.message.success('打印文件已生成');
    await modalApi.close();
  } catch (error) {
    window.message.error(
      error instanceof Error ? error.message : '打印文件生成失败，请稍后重试',
    );
  } finally {
    modalApi.setState({ confirmLoading: false });
  }
}
</script>

<template>
  <BasicModal :title="title" width="620">
    <Alert
      v-if="recordsError"
      type="error"
      show-icon
      :message="recordsError"
      class="mb-4"
    >
      <template #action>
        <Button size="small" :loading="recordsLoading" @click="loadRecords()">
          重试
        </Button>
      </template>
    </Alert>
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
    <div v-if="template" class="text-muted-foreground text-xs">
      仅显示模板绑定表单版本 v{{ templateVersion }}
      的单据；模板占位符经字段映射从单据数据取值，内置字段 businessId /
      businessTitle / instanceId 可直接使用。
    </div>
  </BasicModal>
</template>
