import type { MaybeRef, MaybeRefOrGetter } from 'vue';

import type { DocumentApi } from '../api/index.js';

import { onBeforeUnmount, ref, shallowRef, toValue, unref, watch } from 'vue';

export interface UseDocumentBlobOptions {
  api?: MaybeRef<
    | Pick<
        DocumentApi,
        | 'documentPreview'
        | 'documentPublicShareContent'
        | 'documentRecyclePreview'
      >
    | undefined
  >;
  documentId?: MaybeRefOrGetter<null | string | undefined>;
  enabled?: MaybeRefOrGetter<boolean>;
  /**
   * 自定义原文读取（如知识库原文内容接口）；提供时优先于 api，也不再强制要求 documentId。
   * 支持响应式引用或稳定函数引用，变更后会自动重新加载；卸载/重载时通过 signal 传递取消信号。
   */
  loadBlob?: MaybeRef<((signal?: AbortSignal) => Promise<Blob>) | undefined>;
  password?: MaybeRefOrGetter<null | string | undefined>;
  recycled?: MaybeRefOrGetter<boolean>;
  shareCode?: MaybeRefOrGetter<null | string | undefined>;
}

/** 文档预览内容加载：匿名分享 → 回收站 → 普通文档三条分支。 */
export function useDocumentBlob(options: UseDocumentBlobOptions) {
  const blob = shallowRef<Blob>();
  const objectUrl = ref('');
  const loading = ref(false);
  const error = ref('');
  let requestVersion = 0;
  let controller: AbortController | undefined;

  function releaseObjectUrl() {
    if (objectUrl.value) {
      URL.revokeObjectURL(objectUrl.value);
      objectUrl.value = '';
    }
  }

  function abortActive() {
    controller?.abort();
    controller = undefined;
  }

  async function fetchBlob(signal: AbortSignal): Promise<Blob> {
    const loadBlob = unref(options.loadBlob);
    if (loadBlob) {
      return loadBlob(signal);
    }
    const api = unref(options.api);
    if (!api) {
      throw new Error('缺少预览接口配置');
    }
    const shareCode = toValue(options.shareCode);
    if (shareCode) {
      return api.documentPublicShareContent({
        code: shareCode,
        download: false,
        password: toValue(options.password),
      });
    }
    const documentId = toValue(options.documentId);
    if (!documentId) {
      throw new Error('缺少文档标识，无法加载预览内容');
    }
    return toValue(options.recycled ?? false)
      ? api.documentRecyclePreview(documentId)
      : api.documentPreview(documentId);
  }

  async function load() {
    const version = ++requestVersion;
    abortActive();
    releaseObjectUrl();
    blob.value = undefined;
    error.value = '';

    if (!toValue(options.enabled ?? true)) {
      loading.value = false;
      return;
    }

    const documentId = toValue(options.documentId);
    const shareCode = toValue(options.shareCode);
    if (!unref(options.loadBlob) && !documentId && !shareCode) {
      error.value = '缺少文档标识，无法加载预览内容';
      loading.value = false;
      return;
    }

    const activeController = new AbortController();
    controller = activeController;
    loading.value = true;
    try {
      const result = await fetchBlob(activeController.signal);
      if (version !== requestVersion) {
        return;
      }
      blob.value = result;
      objectUrl.value = URL.createObjectURL(result);
    } catch (caught) {
      if (version === requestVersion) {
        error.value =
          caught instanceof Error ? caught.message : '文档内容加载失败';
      }
    } finally {
      if (version === requestVersion) {
        loading.value = false;
        if (controller === activeController) {
          controller = undefined;
        }
      }
    }
  }

  watch(
    [
      () => toValue(options.documentId),
      () => toValue(options.shareCode),
      () => toValue(options.password),
      () => toValue(options.recycled ?? false),
      () => toValue(options.enabled ?? true),
      () => unref(options.api),
      () => unref(options.loadBlob),
    ],
    () => void load(),
    { immediate: true },
  );

  onBeforeUnmount(() => {
    requestVersion += 1;
    abortActive();
    releaseObjectUrl();
  });

  return { blob, error, load, loading, objectUrl, releaseObjectUrl };
}
