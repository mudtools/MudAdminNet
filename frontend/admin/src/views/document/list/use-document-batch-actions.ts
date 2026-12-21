import type { DocumentItem } from '@/api/document/model';
import type { MenuProps } from 'antdv-next';

import type { ComputedRef } from 'vue';

import type { BatchActionKey, DocumentTranslator } from './document-list-model';

import { computed, h, ref } from 'vue';

import { documentBatchDownload, documentRemove } from '@/api/document';
import { downloadFileFromBlob } from '@/utils/download';
import { errorMessage } from '@/views/document/shared';
import {
  DeleteOutlined,
  DownloadOutlined,
  ShareAltOutlined,
  SwapOutlined,
} from '@antdv-next/icons';
import { message, Modal } from 'antdv-next';

import { BATCH_ROW_ACTION, isAllowed } from './document-list-model';

export interface UseDocumentBatchActionsOptions {
  canDownload: boolean;
  canEdit: boolean;
  canRemove: boolean;
  canShare: boolean;
  clearSelection: () => void;
  ensureBatchWithinLimit: (mode?: 'default' | 'download') => boolean;
  getSelectedRows: () => DocumentItem[];
  hasSelection: ComputedRef<boolean>;
  openMove: (selectedKeys: string[]) => void;
  openShare: (documents: DocumentItem[]) => void;
  refresh: () => Promise<unknown> | unknown;
  selectedKeys: ComputedRef<string[]>;
  t: DocumentTranslator;
}

/**
 * 批量操作：菜单项与可用性、批量删除 / 下载 / 分享 / 转移。
 * 选中态与校验来自 useDocumentSelection，动作落点由页面注入。
 */
export function useDocumentBatchActions(
  options: UseDocumentBatchActionsOptions,
) {
  const { t } = options;
  const batchDownloading = ref(false);

  const batchActionDisabled = computed(() => ({
    download: !options.hasSelection.value || !options.canDownload,
    move: !options.hasSelection.value || !options.canEdit,
    remove: !options.hasSelection.value || !options.canRemove,
    share: !options.hasSelection.value || !options.canShare,
  }));

  /** 批量操作统一收进「批量操作」下拉，避免工具栏在窄屏下被裁切 */
  const batchMenuItems = computed<MenuProps['items']>(() => [
    {
      danger: true,
      disabled: batchActionDisabled.value.remove,
      icon: h(DeleteOutlined),
      key: 'remove',
      label: t('pages.document.list.batchRemove'),
    },
    {
      disabled: batchActionDisabled.value.download,
      icon: h(DownloadOutlined),
      key: 'download',
      label: t('pages.document.list.batchDownload'),
    },
    {
      disabled: batchActionDisabled.value.share,
      icon: h(ShareAltOutlined),
      key: 'share',
      label: t('pages.document.list.batchShare'),
    },
    {
      disabled: batchActionDisabled.value.move,
      icon: h(SwapOutlined),
      key: 'move',
      label: t('pages.document.list.batchMove'),
    },
  ]);

  /**
   * 提交前按行内 allowedActions 过滤不可操作行，避免整批请求因个别越权行失败。
   * 返回 null 表示全部被过滤，调用方应直接拦截本次批量操作。
   */
  function selectOperableRows(key: BatchActionKey): DocumentItem[] | null {
    const rows = options.getSelectedRows();
    const action = BATCH_ROW_ACTION[key];
    const operable = rows.filter((row) => isAllowed(row, action));
    const skipped = rows.length - operable.length;
    if (skipped > 0) {
      message.warning(
        t('pages.document.list.batchSkippedInoperable', { count: skipped }),
      );
    }
    return operable.length ? operable : null;
  }

  async function handleBatchRemove() {
    if (!options.hasSelection.value) {
      return;
    }
    const operable = selectOperableRows('remove');
    if (!operable) {
      return;
    }
    try {
      await documentRemove(operable.map((row) => row.id));
      message.success(
        t('pages.document.list.batchRemoveSuccess', {
          count: operable.length,
        }),
      );
      options.clearSelection();
      await options.refresh();
    } catch (caught) {
      message.error(
        errorMessage(caught, t('pages.document.list.batchRemoveFailed')),
      );
    }
  }

  async function handleBatchDownload() {
    if (!options.hasSelection.value) {
      return;
    }
    const operable = selectOperableRows('download');
    if (!operable) {
      return;
    }
    batchDownloading.value = true;
    try {
      const blob = await documentBatchDownload(operable.map((row) => row.id));
      downloadFileFromBlob({ fileName: 'documents.zip', source: blob });
    } catch (caught) {
      message.error(
        errorMessage(caught, t('pages.document.list.batchDownloadFailed')),
      );
    } finally {
      batchDownloading.value = false;
    }
  }

  function handleBatchAction(key: string) {
    if (key === 'remove') {
      if (
        batchActionDisabled.value.remove ||
        !options.ensureBatchWithinLimit()
      ) {
        return;
      }
      Modal.confirm({
        title: t('pages.document.list.confirmBatchRemove'),
        okType: 'danger',
        onOk: () => handleBatchRemove(),
      });
      return;
    }
    if (key === 'download') {
      if (
        batchActionDisabled.value.download ||
        !options.ensureBatchWithinLimit('download')
      ) {
        return;
      }
      void handleBatchDownload();
      return;
    }
    if (key === 'share') {
      if (
        batchActionDisabled.value.share ||
        !options.ensureBatchWithinLimit()
      ) {
        return;
      }
      const operable = selectOperableRows('share');
      if (operable) {
        options.openShare(operable);
      }
      return;
    }
    if (key === 'move') {
      if (batchActionDisabled.value.move || !options.ensureBatchWithinLimit()) {
        return;
      }
      const operable = selectOperableRows('move');
      if (operable) {
        options.openMove(operable.map((row) => row.id));
      }
    }
  }

  return {
    batchActionDisabled,
    batchDownloading,
    batchMenuItems,
    handleBatchAction,
    handleBatchDownload,
    handleBatchRemove,
  };
}
