import type { MaybeRefOrGetter } from 'vue';

import type { DocumentApi } from '../api/index.js';

import { onBeforeUnmount, ref, shallowRef, toValue, watch } from 'vue';

export interface UseDocumentBlobOptions {
  api?: Pick<
    DocumentApi,
    'documentPreview' | 'documentPublicShareContent' | 'documentRecyclePreview'
  >;
  documentId?: MaybeRefOrGetter<null | string | undefined>;
  enabled?: MaybeRefOrGetter<boolean>;
  /**
   * 自定义原文读取（如知识库原文内容接口）；提供时优先于 api，也不再强制要求 documentId。
   * 该函数不参与响应式依赖，调用方应传入稳定引用，变更后显式调用返回的 load()。
   */
  loadBlob?: () => Promise<Blob>;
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

  function releaseObjectUrl() {
    if (objectUrl.value) {
      URL.revokeObjectURL(objectUrl.value);
      objectUrl.value = '';
    }
  }

  async function fetchBlob(): Promise<Blob> {
    const { api, loadBlob } = options;
    if (loadBlob) {
      return loadBlob();
    }
    if (!api) {
      throw new Error('缺少预览接口配置');
    }
    const documentId = toValue(options.documentId) as string;
    const shareCode = toValue(options.shareCode);
    if (shareCode) {
      return api.documentPublicShareContent({
        code: shareCode,
        download: false,
        password: toValue(options.password),
      });
    }
    return toValue(options.recycled ?? false)
      ? api.documentRecyclePreview(documentId)
      : api.documentPreview(documentId);
  }

  async function load() {
    const version = ++requestVersion;
    releaseObjectUrl();
    blob.value = undefined;
    error.value = '';

    if (!toValue(options.enabled ?? true)) {
      loading.value = false;
      return;
    }

    const documentId = toValue(options.documentId);
    const shareCode = toValue(options.shareCode);
    if (!options.loadBlob && !documentId && !shareCode) {
      error.value = '缺少文档标识，无法加载预览内容';
      return;
    }

    loading.value = true;
    try {
      const result = await fetchBlob();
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
    ],
    () => void load(),
    { immediate: true },
  );

  onBeforeUnmount(() => {
    requestVersion += 1;
    releaseObjectUrl();
  });

  return { blob, error, load, loading, objectUrl, releaseObjectUrl };
}
