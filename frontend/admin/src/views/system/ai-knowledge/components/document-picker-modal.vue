<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';
import type { SelectorItem } from '@mud/selectors';

import { computed } from 'vue';

import { documentBatchKnowledgeImport } from '@/api/document';
import {
  createDocumentSelectorSource,
  documentSelectorColumns,
  documentStateLabels,
} from '@/components/selectors';
import { SelectorDialog } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import { message, Modal } from 'antdv-next';

const props = defineProps<{
  knowledgeId: string;
  open: boolean;
}>();

const emit = defineEmits<{
  changed: [];
  'update:open': [value: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/** 与后端 `DocumentKnowledgeImportLimits.MaxDocuments` 保持一致 */
const MAX_DOCUMENTS = 100;

/** 按目标库构造数据源：「已在库 / 无编辑权限」由数据源合成，弹窗只负责展示与提交 */
const documentSource = computed(() =>
  createDocumentSelectorSource({ knowledgeId: props.knowledgeId }),
);
const columns = computed(() =>
  documentSelectorColumns(t, { withImportState: true }),
);

function toRows(items: SelectorItem[]): DocumentItem[] {
  return items
    .map((item) => item.raw as DocumentItem | undefined)
    .filter((row): row is DocumentItem => Boolean(row));
}

/** 未发布内容导入前二次确认（D-8）：读者会按本库授权看到其内容 */
function confirmUnpublished(items: SelectorItem[]): Promise<boolean> {
  const rows = toRows(items);
  if (rows.every((row) => row.status === 'Published')) {
    return Promise.resolve(true);
  }
  return new Promise((resolve) => {
    Modal.confirm({
      cancelText: t('pages.common.cancel'),
      content: t('pages.system.aiKnowledge.documentPickerDraftWarning'),
      okText: t('pages.common.confirm'),
      onCancel: () => resolve(false),
      onOk: () => resolve(true),
      title: t('pages.common.tip'),
    });
  });
}

async function submit(items: SelectorItem[]) {
  const result = await documentBatchKnowledgeImport({
    documentIds: toRows(items).map((row) => String(row.id)),
    knowledgeIds: [props.knowledgeId],
  });
  const submitted = result.submittedDocumentIds.length;
  const duplicated = result.duplicatedDocumentIds.length;
  if (submitted > 0) {
    message.success(
      t('pages.system.aiKnowledge.importSubmitted', { count: submitted }),
    );
  }
  if (duplicated > 0) {
    message.info(
      t('pages.system.aiKnowledge.importDuplicated', { count: duplicated }),
    );
  }
  if (submitted === 0 && duplicated === 0) {
    message.info(t('pages.system.aiKnowledge.importNothing'));
  }
  emit('changed');
  return true;
}
</script>

<template>
  <!-- 按知识库重建弹窗：数据源带目标库上下文，切库必须换一份缓存 -->
  <SelectorDialog
    :key="knowledgeId"
    :before-submit="confirmUnpublished"
    :columns="columns"
    :max-select="MAX_DOCUMENTS"
    mode="multiple"
    :ok-text="$t('pages.system.aiKnowledge.importFromDocumentCenter')"
    :open="open"
    :source="documentSource"
    :status-labels="documentStateLabels(t)"
    :submit-handler="submit"
    :title="$t('pages.system.aiKnowledge.documentPickerTitle')"
    @update:open="emit('update:open', $event)"
  />
</template>
