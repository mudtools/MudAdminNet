import type { Ref } from 'vue';

import type { DocumentPermissions } from './use-document-permissions';
import type { DocumentQueryResult } from './use-document-query';

import { computed, onBeforeUnmount, ref, watch } from 'vue';

import { aiKnowledgeDocumentExport } from '@/api/ai/knowledge';
import { useAiKnowledgeUploadStore } from '@/stores';
import { downloadFileFromBlob } from '@/utils/download';
import { message } from 'antdv-next';

type Translate = (key: string, params?: Record<string, unknown>) => string;

export interface DocumentsToolbarDeps {
  currentFilters: DocumentQueryResult['currentFilters'];
  knowledgeId: Ref<string>;
  knowledgeName: Ref<string>;
  onChanged: () => void;
  permissions: DocumentPermissions;
  reload: () => void;
  t: Translate;
}

/** 工具栏装配：上传队列订阅、导出与上传入口禁用口径的唯一来源 */
export function useDocumentsToolbar(deps: DocumentsToolbarDeps) {
  const {
    currentFilters,
    knowledgeId,
    knowledgeName,
    onChanged,
    permissions,
    reload,
    t,
  } = deps;

  const uploadStore = useAiKnowledgeUploadStore();
  const uploadOpen = ref(false);

  /** 当前库排队中 / 上传中的任务数：工具栏按钮据此展示后台进度并保持可点击 */
  const uploadActiveCount = computed(
    () =>
      uploadStore
        .tasksOf(knowledgeId.value)
        .filter(
          (task) => task.status === 'queued' || task.status === 'uploading',
        ).length,
  );

  /** 上传按钮仅按库启停禁用（后台有任务时仍可点开弹窗查看进度） */
  const uploadDisabled = computed(() => !permissions.knowledgeEnabled.value);
  const uploadDisabledReason = computed(() =>
    permissions.knowledgeEnabled.value
      ? ''
      : t('pages.ai.knowledge.knowledgeDisabledTip'),
  );

  function openUploadModal() {
    if (!permissions.canUpload.value) {
      return;
    }
    uploadOpen.value = true;
  }

  let unsubscribeSettled: (() => void) | null = null;

  /** 批次结束且至少成功一个文件时回第 1 页并通知父级更新摘要 */
  function subscribeSettled() {
    unsubscribeSettled?.();
    unsubscribeSettled = uploadStore.onSettled(knowledgeId.value, () => {
      reload();
      onChanged();
    });
  }
  subscribeSettled();
  watch(knowledgeId, subscribeSettled);
  onBeforeUnmount(() => unsubscribeSettled?.());

  const exportingDocuments = ref(false);

  async function handleExportDocuments() {
    exportingDocuments.value = true;
    try {
      const blob = await aiKnowledgeDocumentExport(
        knowledgeId.value,
        currentFilters(),
      );
      downloadFileFromBlob({
        fileName: t('pages.ai.knowledge.exportFileName', {
          name: knowledgeName.value,
        }),
        source: blob,
      });
    } catch (caught) {
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.exportDocumentsFailed'),
      );
    } finally {
      exportingDocuments.value = false;
    }
  }

  return {
    exportingDocuments,
    handleExportDocuments,
    openUploadModal,
    uploadActiveCount,
    uploadDisabled,
    uploadDisabledReason,
    uploadOpen,
  };
}

export type DocumentsToolbar = ReturnType<typeof useDocumentsToolbar>;
