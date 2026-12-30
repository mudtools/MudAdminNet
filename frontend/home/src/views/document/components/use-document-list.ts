import type {
  DocumentCategory,
  DocumentItem,
  DocumentPolicy,
  DocumentScope,
  DocumentStatus,
} from '@mud/contracts/document';
import type { SearchField, SearchValues } from '@mud/ui/business';
import type { TableColumnsType } from 'antdv-next';

import { computed, onMounted, ref, watch } from 'vue';

import { documentApi } from '@/api/document';
import { getDictOptions } from '@/utils/dict';
import { saveBlobFile } from '@mud/documents/preview';
import { DictEnum, formatMinute } from '@mud/foundation';
import { flattenCategories, formatFileSize } from '@mud/foundation/document';
import { useMudI18n } from '@mud/ui/locales';
import { message, Modal } from 'antdv-next';

function toDocumentStatus(
  value: number | string | undefined,
): DocumentStatus | undefined {
  return value === 'Archived' || value === 'Draft' || value === 'Published'
    ? value
    : undefined;
}

/** 文档浏览页数据编排：列表 / 搜索分页 / 上传校验 / 行级写操作共享同一份状态 */
export function useDocumentList(props: { scope: DocumentScope }) {
  const { t } = useMudI18n();

  const loading = ref(false);
  const rows = ref<DocumentItem[]>([]);
  const total = ref(0);
  const pageNum = ref(1);
  const pageSize = ref(10);
  const keyword = ref('');
  const categoryId = ref<string>();
  const status = ref<DocumentStatus>();
  const categories = ref<DocumentCategory[]>([]);
  const policy = ref<DocumentPolicy>();
  const uploadCategoryId = ref<string>();
  const uploading = ref(false);

  const editOpen = ref(false);
  const editRecord = ref<DocumentItem>();
  const editName = ref('');

  const statusOptions = computed(() =>
    getDictOptions(DictEnum.DOCUMENT_STATUS),
  );

  const columns = computed<TableColumnsType<DocumentItem>>(() => [
    {
      dataIndex: 'name',
      key: 'name',
      title: t('pages.home.document.browser.columnName'),
      width: 320,
    },
    {
      dataIndex: 'status',
      key: 'status',
      title: t('pages.common.status'),
      width: 100,
    },
    {
      dataIndex: 'fileSize',
      key: 'fileSize',
      title: t('pages.home.document.browser.columnSize'),
      width: 110,
    },
    {
      dataIndex: 'ownerName',
      key: 'ownerName',
      title: t('pages.home.document.browser.columnOwner'),
      width: 130,
    },
    {
      dataIndex: 'updateTime',
      key: 'updateTime',
      title: t('pages.home.document.browser.columnUpdateTime'),
      width: 170,
    },
    { key: 'actions', title: t('pages.common.action'), width: 230 },
  ]);

  const categoryOptions = computed(() =>
    flattenCategories(categories.value).map((item) => ({
      label: item.name,
      value: String(item.id),
    })),
  );

  /** 高级筛选字段：分类与状态，随分类树加载更新选项 */
  const fields = computed<SearchField[]>(() => [
    {
      label: t('pages.home.document.browser.filterCategory'),
      name: 'categoryId',
      options: categoryOptions.value,
      placeholder: t('pages.home.document.browser.allCategories'),
      type: 'select',
    },
    {
      label: t('pages.common.status'),
      name: 'status',
      options: statusOptions.value,
      placeholder: t('pages.home.document.browser.allStatus'),
      type: 'select',
    },
  ]);

  async function loadPolicy() {
    try {
      policy.value = await documentApi.documentPolicy();
    } catch {
      policy.value = undefined;
    }
  }

  async function loadCategories() {
    try {
      categories.value = await documentApi.documentCategoryTree();
      uploadCategoryId.value ||= flattenCategories(categories.value)[0]?.id;
    } catch {
      categories.value = [];
    }
  }

  async function load() {
    loading.value = true;
    try {
      const result = await documentApi.documentList({
        categoryId: categoryId.value,
        keyword: keyword.value.trim() || undefined,
        pageNum: pageNum.value,
        pageSize: pageSize.value,
        scope: props.scope,
        status: status.value,
      });
      rows.value = result.rows;
      total.value = result.total;
    } catch (error) {
      message.error(
        error instanceof Error
          ? error.message
          : t('pages.home.document.browser.loadFailed'),
      );
    } finally {
      loading.value = false;
    }
  }

  function handleSearch(values: SearchValues) {
    keyword.value = String(values.keyword ?? '').trim();
    const category = values.categoryId;
    categoryId.value = category == null ? undefined : String(category);
    status.value = toDocumentStatus(values.status);
    pageNum.value = 1;
    void load();
  }

  function handleReset() {
    keyword.value = '';
    categoryId.value = undefined;
    status.value = undefined;
    pageNum.value = 1;
    void load();
  }

  function handlePageChange(page: number, size: number) {
    pageNum.value = page;
    pageSize.value = size;
    void load();
  }

  function formatTime(value?: null | string) {
    return formatMinute(value) || '-';
  }

  function openEdit(record: DocumentItem) {
    editRecord.value = record;
    editName.value = record.name;
    editOpen.value = true;
  }

  async function submitEdit() {
    const record = editRecord.value;
    const name = editName.value.trim();
    if (!record) {
      return;
    }
    if (!name) {
      message.warning(t('pages.home.document.browser.nameRequired'));
      return;
    }
    try {
      await documentApi.documentUpdate(record.id, {
        categoryId: record.categoryId,
        id: record.id,
        name,
        tagIds: record.tagIds,
        version: record.version,
      });
      message.success(t('pages.home.document.browser.nameUpdated'));
      editOpen.value = false;
      await load();
    } catch (error) {
      message.error(
        error instanceof Error
          ? error.message
          : t('pages.home.document.browser.updateFailed'),
      );
    }
  }

  async function downloadRow(record: DocumentItem) {
    try {
      const blob = await documentApi.documentDownload(record.id);
      saveBlobFile(blob, record.name);
    } catch (error) {
      message.error(
        error instanceof Error
          ? error.message
          : t('pages.home.document.browser.downloadFailed'),
      );
    }
  }

  function removeDocument(record: DocumentItem) {
    Modal.confirm({
      content: t('pages.home.document.browser.removeConfirm', {
        name: record.name,
      }),
      okType: 'danger',
      onOk: async () => {
        try {
          await documentApi.documentRemove([record.id]);
          message.success(t('pages.home.document.browser.removeSuccess'));
          await load();
        } catch (error) {
          message.error(
            error instanceof Error
              ? error.message
              : t('pages.home.document.browser.removeFailed'),
          );
        }
      },
      title: t('pages.home.document.browser.removeTitle'),
    });
  }

  async function toggleFavorite(record: DocumentItem) {
    try {
      if (record.favorite) {
        await documentApi.documentFavoriteRemove(record.id);
        record.favorite = false;
        message.success(t('pages.home.document.browser.favoriteRemoved'));
        if (props.scope === 'favorite') {
          await load();
        }
      } else {
        await documentApi.documentFavoriteAdd(record.id);
        record.favorite = true;
        message.success(t('pages.home.document.browser.favoriteAdded'));
      }
    } catch (error) {
      message.error(
        error instanceof Error
          ? error.message
          : t('pages.home.document.browser.favoriteFailed'),
      );
    }
  }

  function validateFile(file: File): string {
    const maxBytes = Number(policy.value?.maxUploadBytes) || 100 * 1024 * 1024;
    if (file.size > maxBytes) {
      return t('pages.home.document.browser.fileSizeExceeded', {
        size: formatFileSize(maxBytes),
      });
    }
    const allowed = (policy.value?.allowedExtensions ?? []).map((item) =>
      item.replace(/^\./, '').toLowerCase(),
    );
    if (allowed.length > 0) {
      const suffix = file.name.split('.').pop()?.toLowerCase() ?? '';
      if (!allowed.includes(suffix)) {
        return t('pages.home.document.browser.unsupportedFileType', {
          suffix: suffix || t('pages.home.document.browser.unknownSuffix'),
        });
      }
    }
    return '';
  }

  /** 上传已校验文件：视图层负责从 input 取文件与重置控件 */
  async function uploadFile(file: File) {
    if (!uploadCategoryId.value) {
      return;
    }
    uploading.value = true;
    try {
      await documentApi.documentUpload({
        categoryId: uploadCategoryId.value,
        file,
        tagIds: [],
      });
      message.success(t('pages.home.document.browser.uploadSuccess'));
      pageNum.value = 1;
      await load();
    } catch (caught) {
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.home.document.browser.uploadFailed'),
      );
    } finally {
      uploading.value = false;
    }
  }

  onMounted(async () => {
    await Promise.all([loadPolicy(), loadCategories()]);
    await load();
  });

  watch(
    () => props.scope,
    () => {
      pageNum.value = 1;
      void load();
    },
  );

  return {
    categories,
    categoryOptions,
    columns,
    downloadRow,
    editName,
    editOpen,
    editRecord,
    fields,
    formatTime,
    handlePageChange,
    handleReset,
    handleSearch,
    load,
    loading,
    openEdit,
    pageNum,
    pageSize,
    policy,
    removeDocument,
    rows,
    statusOptions,
    submitEdit,
    toggleFavorite,
    total,
    uploading,
    uploadCategoryId,
    uploadFile,
    validateFile,
  };
}
