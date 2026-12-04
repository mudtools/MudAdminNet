import type { MaybeRefOrGetter } from 'vue';

import { onBeforeUnmount, ref, shallowRef, toValue, watch } from 'vue';

import type { DocumentApi } from '../api/index.js';

export interface UseDocumentBlobOptions {
  api: Pick<
    DocumentApi,
    'documentPreview' | 'documentPublicShareContent' | 'documentRecyclePreview'
  >;
  documentId?: MaybeRefOrGetter<null | string | undefined>;
  enabled?: MaybeRefOrGetter<boolean>;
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
    if (!documentId && !shareCode) {
      error.value = '缺少文档标识，无法加载预览内容';
      return;
    }

    loading.value = true;
    try {
      const result = shareCode
        ? await options.api.documentPublicShareContent({
            code: shareCode,
            download: false,
            password: toValue(options.password),
          })
        : toValue(options.recycled ?? false)
          ? await options.api.documentRecyclePreview(documentId as string)
          : await options.api.documentPreview(documentId as string);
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
