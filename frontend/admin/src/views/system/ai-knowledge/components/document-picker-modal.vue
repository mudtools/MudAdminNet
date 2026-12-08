<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import { documentBatchKnowledgeImport } from '@/api/document';
import DocumentSelectModal from '@/components/document-select/document-select-modal.vue';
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

/** 未发布内容导入前二次确认（D-8）：读者会按本库授权看到其内容 */
function confirmUnpublished(rows: DocumentItem[]): Promise<boolean> {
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

async function submit(rows: DocumentItem[]) {
  const result = await documentBatchKnowledgeImport({
    documentIds: rows.map((row) => String(row.id)),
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
  <DocumentSelectModal
    :before-submit="confirmUnpublished"
    default-status="Published"
    :knowledge-id="knowledgeId"
    :max-select="MAX_DOCUMENTS"
    :ok-text="$t('pages.system.aiKnowledge.importFromDocumentCenter')"
    :open="open"
    :show-import-state="true"
    :submit-handler="submit"
    :title="$t('pages.system.aiKnowledge.documentPickerTitle')"
    @update:open="emit('update:open', $event)"
  />
</template>
