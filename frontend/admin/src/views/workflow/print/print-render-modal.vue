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
import { useI18n } from '@mud/ui/locales';
import { useDebounceFn } from '@vueuse/core';
import { Alert, Button, Form, FormItem, RadioGroup } from 'antdv-next';

import { outputFormatOptions } from './data';

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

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
  template.value
    ? t('pages.workflow.print.renderTitle', { name: template.value.name })
    : t('pages.workflow.print.renderFallback'),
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
    if (current !== recordsRequestSeq) {
      return;
    }
    const boundVersion = versions.find(
      (item) => String(item.id) === String(currentTemplate.formVersionId),
    )?.version;
    templateVersion.value = boundVersion ?? undefined;
    if (!boundVersion) {
      recordsError.value = t('pages.workflow.print.missingFormVersion');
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
        error instanceof Error
          ? error.message
          : t('pages.workflow.print.recordsLoadFailed');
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
    window.message.warning(t('pages.workflow.print.selectDocumentRequired'));
    return;
  }
  if (!matchesTemplateVersion(record, currentTemplate)) {
    dataId.value = undefined;
    window.message.warning(t('pages.workflow.print.versionMismatch'));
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
    window.message.success(t('pages.workflow.print.renderSuccess'));
    await modalApi.close();
  } catch (error) {
    window.message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.print.renderFailed'),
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
          {{ $t('pages.workflow.print.retry') }}
        </Button>
      </template>
    </Alert>
    <Form :label-col="{ style: { width: '100px' } }">
      <FormItem :label="$t('pages.workflow.print.selectDocument')">
        <Select
          v-model:value="dataId"
          allow-clear
          show-search
          class="w-full"
          :filter-option="false"
          :loading="recordsLoading"
          :options="options"
          :placeholder="$t('pages.workflow.print.searchDocumentPlaceholder')"
          @search="searchRecords"
        />
      </FormItem>
      <FormItem :label="$t('pages.workflow.print.outputFormat')">
        <RadioGroup
          v-model:value="outputFormat"
          button-style="solid"
          option-type="button"
          :options="formats"
        />
      </FormItem>
    </Form>
    <div v-if="template" class="text-muted-foreground text-xs">
      {{ $t('pages.workflow.print.renderHint', { version: templateVersion }) }}
    </div>
  </BasicModal>
</template>
