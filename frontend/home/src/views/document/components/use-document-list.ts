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
import { normalizeDownloadName, saveBlobFile } from '@mud/documents/preview';
import { DictEnum, formatMinute } from '@mud/foundation';
import { flattenCategories } from '@mud/foundation/document';
import { useMudI18n } from '@mud/ui/locales';
import { message, Modal } from 'antdv-next';

import { createDocumentFileValidator } from './document-file-validator';

function toDocumentStatus(value: unknown): DocumentStatus | undefined {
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
  const policyLoadFailed = ref(false);

  const editOpen = ref(false);
  const editRecord = ref<DocumentItem>();
  const editName = ref('');
  const editSubmitting = ref(false);
  const downloadingRows = new Set<string>();
  const favoritePendingRows = new Set<string>();
  let requestVersion = 0;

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
      // 策略不可用不阻塞选择：放行后由服务端校验，仅提示一次
      policy.value = undefined;
      policyLoadFailed.value = true;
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
    const version = ++requestVersion;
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
      if (version !== requestVersion) {
        return;
      }
      rows.value = result.rows;
      total.value = result.total;
    } catch (error) {
      if (version !== requestVersion) {
        return;
      }
      message.error(
        error instanceof Error
          ? error.message
          : t('pages.home.document.browser.loadFailed'),
      );
    } finally {
      if (version === requestVersion) {
        loading.value = false;
      }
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
    if (!record || editSubmitting.value) {
      return;
    }
    if (!name) {
      message.warning(t('pages.home.document.browser.nameRequired'));
      return;
    }
    editSubmitting.value = true;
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
    } finally {
      editSubmitting.value = false;
    }
  }

  async function downloadRow(record: DocumentItem) {
    if (downloadingRows.has(record.id)) {
      return;
    }
    downloadingRows.add(record.id);
    try {
      const blob = await documentApi.documentDownload(record.id);
      saveBlobFile(blob, normalizeDownloadName(record.name, record.fileSuffix));
    } catch (error) {
      message.error(
        error instanceof Error
          ? error.message
          : t('pages.home.document.browser.downloadFailed'),
      );
    } finally {
      downloadingRows.delete(record.id);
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
    if (favoritePendingRows.has(record.id)) {
      return;
    }
    favoritePendingRows.add(record.id);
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
    } finally {
      favoritePendingRows.delete(record.id);
    }
  }

  /** 上传已校验文件：视图层负责从 input 取文件与重置控件 */
  const validateFile = createDocumentFileValidator(
    () => policy.value,
    () => policyLoadFailed.value,
  );

  async function uploadFile(file: File) {
    if (!uploadCategoryId.value) {
      message.warning(t('pages.home.document.browser.categoryRequired'));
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

  onMounted(() => {
    // 三类请求互不依赖，首屏并行发出
    void Promise.all([loadPolicy(), loadCategories(), load()]);
  });

  watch(
    () => props.scope,
    () => {
      pageNum.value = 1;
      void load();
    },
  );

  return {
    categoryOptions,
    columns,
    downloadRow,
    editName,
    editOpen,
    editSubmitting,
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
    policyLoadFailed,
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
