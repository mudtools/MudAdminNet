import type {
  AiKnowledgeDocument,
  AiKnowledgeOcrMode,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';
import type { MenuProps } from 'antdv-next';

import type { Ref } from 'vue';

import type { DocumentPresenters } from '../utils/document-presenters';

import { h } from 'vue';

import {
  aiKnowledgeCancelIndex,
  aiKnowledgeDownload,
  aiKnowledgeRemoveDocument,
  aiKnowledgeReprocess,
} from '@/api/ai/knowledge';
import { downloadFileFromBlob } from '@/utils/download';
import {
  DeleteOutlined,
  DownloadOutlined,
  StopOutlined,
  SyncOutlined,
  ThunderboltOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { message, Modal } from 'antdv-next';

import { canDownloadOriginal } from '../../utils/helpers';

export interface DocumentRowActionsDeps {
  canRead: () => boolean;
  canRemoveDocument: () => boolean;
  canReprocess: () => boolean;
  knowledgeId: Ref<ID>;
  onChanged: () => void;
  presenters: DocumentPresenters;
  refresh: () => void;
}

/** 行内操作与「更多」菜单：下载 / 各档位重跑 / 取消索引 / 删除 */
export function useDocumentRowActions(deps: DocumentRowActionsDeps) {
  const { t } = useI18n() as unknown as {
    t: (key: string, params?: Record<string, unknown>) => string;
  };
  const {
    canRead,
    canRemoveDocument,
    canReprocess,
    knowledgeId,
    onChanged,
    presenters,
    refresh,
  } = deps;

  async function handleDownload(document: AiKnowledgeDocument) {
    try {
      const blob = await aiKnowledgeDownload(knowledgeId.value, document.id);
      downloadFileFromBlob({ fileName: document.fileName, source: blob });
    } catch (caught) {
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.downloadFailed'),
      );
    }
  }

  async function handleReprocess(
    document: AiKnowledgeDocument,
    ocrMode?: AiKnowledgeOcrMode,
  ) {
    try {
      await aiKnowledgeReprocess(knowledgeId.value, document.id, ocrMode);
      const submittedKey =
        ocrMode === 'Vision'
          ? 'pages.ai.knowledge.visionReprocessSubmitted'
          : ocrMode === 'Enhanced'
            ? 'pages.ai.knowledge.enhancedReprocessSubmitted'
            : ocrMode === 'Basic'
              ? 'pages.ai.knowledge.basicReprocessSubmitted'
              : 'pages.ai.knowledge.reprocessSubmitted';
      message.success(t(submittedKey));
      refresh();
      onChanged();
    } catch (caught) {
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.reprocessFailed'),
      );
    }
  }

  async function handleRemove(document: AiKnowledgeDocument) {
    try {
      await aiKnowledgeRemoveDocument(knowledgeId.value, document.id);
      message.success(t('pages.ai.knowledge.removedMessage'));
      refresh();
      onChanged();
    } catch (caught) {
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.removeFailed'),
      );
    }
  }

  async function handleCancelIndex(document: AiKnowledgeDocument) {
    try {
      await aiKnowledgeCancelIndex(knowledgeId.value, document.id);
      message.success(t('pages.ai.knowledge.cancelIndexSubmitted'));
      refresh();
      onChanged();
    } catch (caught) {
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.cancelIndexFailed'),
      );
    }
  }

  /**
   * 行内次级操作收进「更多」下拉：常驻列只保留「查看分段」，
   * 否则五个文字按钮需要近 400px，会把文件列挤到只剩一百多像素。
   */
  function rowActionItems(
    document: AiKnowledgeDocument,
  ): NonNullable<MenuProps['items']> {
    const items: NonNullable<MenuProps['items']> = [];
    if (canRead() && canDownloadOriginal(document)) {
      items.push({
        icon: h(DownloadOutlined),
        key: 'download',
        label: t('pages.common.download'),
      });
    }
    if (canReprocess() && presenters.canStartCancel(document)) {
      items.push({
        icon: h(StopOutlined),
        key: 'cancel',
        label: t('pages.ai.knowledge.cancelIndexAction'),
      });
    }
    if (
      canReprocess() &&
      (document.status === 'Ready' ||
        document.status === 'Failed' ||
        document.status === 'Cancelled')
    ) {
      items.push({
        icon: h(SyncOutlined),
        key: 'reprocess',
        label: t('pages.ai.knowledge.reprocessAction'),
      });
      items.push({
        icon: h(ThunderboltOutlined),
        key: 'basicReprocess',
        label: t('pages.ai.knowledge.basicReprocessAction'),
      });
      items.push({
        icon: h(ThunderboltOutlined),
        key: 'enhancedReprocess',
        label: t('pages.ai.knowledge.enhancedReprocessAction'),
      });
      items.push({
        icon: h(ThunderboltOutlined),
        key: 'visionReprocess',
        label: t('pages.ai.knowledge.visionReprocessAction'),
      });
    }
    if (canRemoveDocument()) {
      items.push({
        danger: true,
        icon: h(DeleteOutlined),
        key: 'remove',
        label: t('pages.common.delete'),
      });
    }
    return items;
  }

  /** 下拉动作分发：重新索引/删除仍需二次确认，避免误触重置全部分段 */
  function handleRowAction(key: string, document: AiKnowledgeDocument) {
    if (key === 'download') {
      void handleDownload(document);
      return;
    }
    if (key === 'reprocess') {
      Modal.confirm({
        title: t('pages.ai.knowledge.reprocessConfirm'),
        onOk: () => handleReprocess(document),
      });
      return;
    }
    if (key === 'cancel') {
      Modal.confirm({
        title: t('pages.ai.knowledge.cancelIndexConfirm'),
        onOk: () => handleCancelIndex(document),
      });
      return;
    }
    if (key === 'basicReprocess') {
      Modal.confirm({
        title: t('pages.ai.knowledge.basicReprocessConfirm'),
        onOk: () => handleReprocess(document, 'Basic'),
      });
      return;
    }
    if (key === 'enhancedReprocess') {
      Modal.confirm({
        title: t('pages.ai.knowledge.enhancedReprocessConfirm'),
        onOk: () => handleReprocess(document, 'Enhanced'),
      });
      return;
    }
    if (key === 'visionReprocess') {
      Modal.confirm({
        title: t('pages.ai.knowledge.visionReprocessConfirm'),
        onOk: () => handleReprocess(document, 'Vision'),
      });
      return;
    }
    if (key === 'remove') {
      Modal.confirm({
        okType: 'danger',
        title: t('pages.ai.knowledge.removeDocConfirm'),
        onOk: () => handleRemove(document),
      });
    }
  }

  return { handleRowAction, rowActionItems };
}

export type DocumentRowActions = ReturnType<typeof useDocumentRowActions>;
