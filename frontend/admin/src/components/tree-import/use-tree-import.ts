import type { TreeImportAdapter } from '@/api/tree-import';
import type { TreeImportPreviewVo } from '@mud/contracts';

import { computed, onBeforeUnmount, ref, watch } from 'vue';

import { $t } from '@/locales';
import { isRequestNotifiedError } from '@/utils/http/error';
import { message } from 'antdv-next';

export type TreeImportTabKey = 'excel' | 'text';

interface UseTreeImportOptions {
  adapter: () => TreeImportAdapter | undefined;
  closeModal: () => Promise<void>;
  onReload: () => void;
}

function requireAdapterOf(adapter: () => TreeImportAdapter | undefined) {
  const current = adapter();
  if (!current) {
    throw new Error('导入通道未注入');
  }
  return current;
}

export function useTreeImport(options: UseTreeImportOptions) {
  const activeTab = ref<TreeImportTabKey>('excel');
  const file = ref<File | null>(null);
  const fileName = ref('');
  const text = ref('');
  /** 预览结果；入库失败时用服务端返回的错误清单覆盖，便于继续修正 */
  const preview = ref<null | TreeImportPreviewVo>(null);
  const parsing = ref(false);
  const importing = ref(false);

  let debounceTimer: ReturnType<typeof setTimeout> | undefined;
  /** 单调递增的解析请求号：任何输入变化都会作废旧响应，避免旧预览覆盖新结果 */
  let parseRequestId = 0;

  const previewNodes = computed(() => {
    // 按路径排序：父级必然排在子级之前，配合左侧缩进形成预览树
    return [...(preview.value?.nodes ?? [])].sort((a, b) =>
      a.path === b.path ? a.order - b.order : a.path.localeCompare(b.path),
    );
  });

  const canConfirm = computed(
    () =>
      !importing.value &&
      !parsing.value &&
      !!preview.value &&
      preview.value.errorCount === 0 &&
      preview.value.nodes.length > 0,
  );

  const errorColumns = computed(() => {
    const columns = [
      {
        dataIndex: 'rowNumber',
        key: 'rowNumber',
        title: $t('pages.common.treeImport.errorRow'),
        width: 80,
      },
      {
        dataIndex: 'code',
        key: 'code',
        title: $t('pages.common.treeImport.errorCode'),
        width: 180,
      },
      {
        dataIndex: 'message',
        key: 'message',
        title: $t('pages.common.treeImport.errorReason'),
      },
    ];
    if (activeTab.value === 'text') {
      // 原始列用独立 dataIndex，避免与「行号」列重复绑定 rowNumber
      columns.push({
        dataIndex: 'raw',
        key: 'raw',
        title: $t('pages.common.treeImport.rawRow'),
      });
    }
    return columns;
  });

  function resetState() {
    activeTab.value = 'excel';
    file.value = null;
    fileName.value = '';
    text.value = '';
    preview.value = null;
    parsing.value = false;
    importing.value = false;
    parseRequestId += 1;
    if (debounceTimer !== undefined) {
      clearTimeout(debounceTimer);
      debounceTimer = undefined;
    }
  }

  function handleFileChange(event: Event) {
    const input = event.target as HTMLInputElement;
    const selected = input.files?.[0] ?? null;
    file.value = selected;
    fileName.value = selected?.name ?? '';
    preview.value = null;
    invalidatePendingParse();
    // 允许重新选择同一个文件
    input.value = '';
  }

  /** 作废旧解析请求与待触发的防抖任务 */
  function invalidatePendingParse() {
    parseRequestId += 1;
    parsing.value = false;
    if (debounceTimer !== undefined) {
      clearTimeout(debounceTimer);
      debounceTimer = undefined;
    }
  }

  async function parseExcel() {
    if (!file.value) {
      message.warning($t('pages.common.treeImport.chooseFileFirst'));
      return;
    }
    await runParse(() =>
      requireAdapterOf(options.adapter).parseExcel(file.value as File),
    );
  }

  // 文本通道要求边输入边出预览（防抖后调用）：输入变化立即清空旧预览并作废旧请求
  watch(text, () => {
    invalidatePendingParse();
    preview.value = null;
    if (!text.value.trim()) {
      return;
    }
    const requestId = parseRequestId;
    debounceTimer = setTimeout(() => {
      debounceTimer = undefined;
      void runParse(
        () => requireAdapterOf(options.adapter).parseText(text.value),
        requestId,
      );
    }, 400);
  });

  // 切换通道后旧预览不再对应当前输入，直接清空并丢弃在途响应
  watch(activeTab, () => {
    invalidatePendingParse();
    preview.value = null;
  });

  async function runParse(
    task: () => Promise<TreeImportPreviewVo>,
    requestId = ++parseRequestId,
  ) {
    parsing.value = true;
    try {
      const result = await task();
      // 仅最新请求可以写入预览，避免旧响应覆盖新结果
      if (requestId !== parseRequestId) {
        return;
      }
      preview.value = result;
    } catch (error) {
      console.error(error);
      if (requestId === parseRequestId && !isRequestNotifiedError(error)) {
        message.error($t('pages.common.treeImport.requestFailed'));
      }
    } finally {
      if (requestId === parseRequestId) {
        parsing.value = false;
      }
    }
  }

  async function handleConfirm() {
    if (!canConfirm.value) {
      return;
    }
    importing.value = true;
    try {
      const api = requireAdapterOf(options.adapter);
      const result =
        activeTab.value === 'excel'
          ? await api.importExcel(file.value as File)
          : await api.importText(text.value);
      if (result.success) {
        message.success(
          $t('pages.common.treeImport.importSuccess', {
            count: result.successRows,
          }),
        );
        options.onReload();
        await options.closeModal();
        return;
      }
      // 入库期二次校验失败：零落库，用服务端错误清单替换预览供继续修正
      preview.value = {
        errorCount: result.errorCount,
        errors: result.errors,
        nodes: [],
        totalRows: result.totalRows,
        validRows: 0,
      };
      message.error(
        $t('pages.common.treeImport.importFailed', {
          count: result.errorCount,
        }),
      );
    } catch (error) {
      console.error(error);
      if (!isRequestNotifiedError(error)) {
        message.error($t('pages.common.treeImport.requestFailed'));
      }
    } finally {
      importing.value = false;
    }
  }

  onBeforeUnmount(() => {
    parseRequestId += 1;
    if (debounceTimer !== undefined) {
      clearTimeout(debounceTimer);
      debounceTimer = undefined;
    }
  });

  return {
    activeTab,
    canConfirm,
    errorColumns,
    file,
    fileName,
    handleConfirm,
    handleFileChange,
    importing,
    parseExcel,
    parsing,
    preview,
    previewNodes,
    resetState,
    text,
  };
}
