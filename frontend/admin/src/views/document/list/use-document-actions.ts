import type { DocumentCategory, DocumentItem } from '@/api/document/model';
import type { DocumentSearchValues } from '@/views/document/shared';

import type { ComputedRef, Ref } from 'vue';

import type { DocumentTranslator } from './document-list-model';

import { ref } from 'vue';

import {
  documentArchive,
  documentDownload,
  documentExport,
  documentPublish,
  documentRemove,
} from '@/api/document';
import { useVbenModal } from '@/components';
import { downloadFileFromBlob } from '@/utils/download';
import { documentDownloadName, errorMessage } from '@/views/document/shared';
import { message, Modal } from 'antdv-next';

import PermissionModalComponent from '../permission/permission-modal.vue';
import documentEditModal from './document-edit-modal.vue';
import documentKnowledgeModal from './document-knowledge-modal.vue';
import { buildDocumentQuery, isAllowed } from './document-list-model';
import documentMoveModal from './document-move-modal.vue';
import documentPreviewModal from './document-preview-modal.vue';
import documentShareModal from './document-share-modal.vue';

/** 导出与列表同口径筛选，服务端按导出上限取全量，不跟随分页 */
const EXPORT_PAGE_SIZE = 10000;

export interface DocumentSearchHandle {
  getValues?: () => DocumentSearchValues;
}

export interface UseDocumentActionsOptions {
  canDownload: boolean;
  canEdit: boolean;
  canPreview: boolean;
  canSetPermission: boolean;
  categories: Ref<DocumentCategory[]>;
  refresh: () => Promise<unknown> | unknown;
  searchFormRef: Ref<DocumentSearchHandle | undefined>;
  /** 删除成功后同步取消表格勾选并从选中集合移除 */
  uncheckRow: (record: DocumentItem) => void;
  tagOptions: ComputedRef<{ label: string; value: string }[]>;
  t: DocumentTranslator;
}

/**
 * 文档行内与全局动作：弹窗注册与打开、编辑/预览/分享/授权/知识库导入、
 * 下载/导出/删除/状态切换；上传入口由工具栏组件自带。
 */
export function useDocumentActions(options: UseDocumentActionsOptions) {
  const { t } = options;

  const [DocumentEditModal, documentEditModalApi] = useVbenModal({
    connectedComponent: documentEditModal,
  });
  const [DocumentMoveModal, documentMoveModalApi] = useVbenModal({
    connectedComponent: documentMoveModal,
  });
  const [DocumentShareModal, documentShareModalApi] = useVbenModal({
    connectedComponent: documentShareModal,
  });
  const [DocumentPreviewModal, documentPreviewModalApi] = useVbenModal({
    connectedComponent: documentPreviewModal,
  });
  const [DocumentKnowledgeModal, documentKnowledgeModalApi] = useVbenModal({
    connectedComponent: documentKnowledgeModal,
  });
  const [PermissionModal, permissionModalApi] = useVbenModal({
    connectedComponent: PermissionModalComponent,
  });

  const exporting = ref(false);

  function openEdit(record: DocumentItem) {
    documentEditModalApi.setData({
      categories: options.categories.value,
      record,
      tagOptions: options.tagOptions.value,
    });
    documentEditModalApi.open();
  }

  function openPreview(record: DocumentItem) {
    documentPreviewModalApi.setData({
      canDownload: options.canDownload && isAllowed(record, 'download'),
      document: record,
    });
    documentPreviewModalApi.open();
  }

  function openShare(documents: DocumentItem[]) {
    if (documents.length === 0) {
      return;
    }
    documentShareModalApi.setData({ documents });
    documentShareModalApi.open();
  }

  function openCardShare(record: DocumentItem) {
    openShare([record]);
  }

  function openMove(selectedKeys: string[]) {
    documentMoveModalApi.setData({
      categories: options.categories.value,
      ids: selectedKeys,
    });
    documentMoveModalApi.open();
  }

  function openPermission(record: DocumentItem) {
    permissionModalApi.setData({ document: record });
    permissionModalApi.open();
  }

  function openKnowledgeImport(documents: DocumentItem[]) {
    if (documents.length === 0) {
      return;
    }
    documentKnowledgeModalApi.setData({ documents });
    documentKnowledgeModalApi.open();
  }

  function openCardKnowledgeImport(record: DocumentItem) {
    openKnowledgeImport([record]);
  }

  async function handleDownload(record: DocumentItem) {
    try {
      const blob = await documentDownload(record.id);
      downloadFileFromBlob({
        fileName: documentDownloadName(record.name, record.fileSuffix),
        source: blob,
      });
    } catch (caught) {
      message.error(
        errorMessage(caught, t('pages.document.list.downloadFailed')),
      );
    }
  }

  /** 导出与列表同口径筛选；服务端按导出上限取全量，不跟随分页 */
  async function handleExport() {
    const values = options.searchFormRef.value?.getValues?.() ?? {};
    exporting.value = true;
    try {
      const blob = await documentExport(
        buildDocumentQuery(values, { pageNum: 1, pageSize: EXPORT_PAGE_SIZE }),
      );
      downloadFileFromBlob({
        fileName: t('pages.document.list.exportFileName'),
        source: blob,
      });
    } catch (caught) {
      message.error(
        errorMessage(caught, t('pages.document.list.exportFailed')),
      );
    } finally {
      exporting.value = false;
    }
  }

  async function handleRemove(record: DocumentItem) {
    try {
      await documentRemove([record.id]);
      message.success(t('pages.document.list.removeSuccess'));
      options.uncheckRow(record);
      await options.refresh();
    } catch (caught) {
      message.error(
        errorMessage(caught, t('pages.document.list.removeFailed')),
      );
    }
  }

  /** 行动作统一分发：主操作（预览/下载/编辑）与「更多」下拉（状态/分享/授权/知识库/删除）共用。 */
  function handleRowAction(key: string, record: DocumentItem) {
    if (key === 'preview') {
      openPreview(record);
      return;
    }
    if (key === 'download') {
      void handleDownload(record);
      return;
    }
    if (key === 'edit') {
      openEdit(record);
      return;
    }
    if (key === 'status') {
      void handleStatusAction(record);
      return;
    }
    if (key === 'share') {
      openShare([record]);
      return;
    }
    if (key === 'permission') {
      openPermission(record);
      return;
    }
    if (key === 'knowledge') {
      openKnowledgeImport([record]);
      return;
    }
    if (key === 'remove') {
      Modal.confirm({
        title: t('pages.document.list.confirmRemove'),
        okType: 'danger',
        onOk: () => handleRemove(record),
      });
    }
  }

  /** 归档会下线分享，二次确认；发布/重新发布保持轻量直执行。 */
  function handleStatusAction(record: DocumentItem) {
    if (record.status === 'Published') {
      Modal.confirm({
        title: t('pages.document.list.confirmArchive'),
        okType: 'danger',
        onOk: () => void runStatusAction(record),
      });
      return;
    }
    void runStatusAction(record);
  }

  async function runStatusAction(record: DocumentItem) {
    try {
      if (record.status === 'Draft') {
        await documentPublish(record.id, record.version);
        message.success(t('pages.document.list.publishSuccess'));
      } else if (record.status === 'Archived') {
        await documentPublish(record.id, record.version);
        message.success(t('pages.document.list.republishSuccess'));
      } else {
        await documentArchive(record.id, record.version);
        message.success(t('pages.document.list.archiveSuccess'));
      }
      await options.refresh();
    } catch (caught) {
      message.error(
        errorMessage(caught, t('pages.document.list.statusUpdateFailed')),
      );
    }
  }

  return {
    DocumentEditModal,
    DocumentKnowledgeModal,
    DocumentMoveModal,
    DocumentPreviewModal,
    DocumentShareModal,
    PermissionModal,
    exporting,
    openCardKnowledgeImport,
    openCardShare,
    openEdit,
    openKnowledgeImport,
    openMove,
    openPermission,
    openPreview,
    openShare,
    handleDownload,
    handleExport,
    handleRemove,
    handleRowAction,
    handleStatusAction,
  };
}
