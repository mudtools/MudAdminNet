import type { MaybeRefOrGetter } from 'vue';

import type { DocumentApi } from '../api/index.js';

import { computed, ref, toValue } from 'vue';

export interface UseDocumentDownloadOptions {
  api: Pick<
    DocumentApi,
    | 'documentDownload'
    | 'documentPublicShareContent'
    | 'documentRecycleDownload'
  >;
  documentId?: MaybeRefOrGetter<null | string | undefined>;
  fileName?: MaybeRefOrGetter<string | undefined>;
  fileSuffix?: MaybeRefOrGetter<string | undefined>;
  notifyError?: (message: string) => void;
  password?: MaybeRefOrGetter<null | string | undefined>;
  recycled?: MaybeRefOrGetter<boolean>;
  save: (blob: Blob, fileName: string) => void;
  shareCode?: MaybeRefOrGetter<null | string | undefined>;
}

/** 补全扩展名，避免后端返回的文件名缺少后缀时保存成无类型文件。 */
export function normalizeDownloadName(
  fileName: string | undefined,
  fileSuffix: string | undefined,
) {
  const suffix = (fileSuffix || fileName?.split('.').pop() || '')
    .replace(/^\./, '')
    .toLowerCase();
  const name = fileName || `document.${suffix || 'bin'}`;
  if (!suffix || name.toLowerCase().endsWith(`.${suffix}`)) {
    return name;
  }
  return `${name}.${suffix}`;
}

/** 文档下载：匿名分享 → 回收站 → 普通文档三条分支，由壳层注入保存与提示。 */
export function useDocumentDownload(options: UseDocumentDownloadOptions) {
  const downloading = ref(false);

  const downloadName = computed(() =>
    normalizeDownloadName(
      toValue(options.fileName),
      toValue(options.fileSuffix),
    ),
  );

  async function download() {
    if (downloading.value) {
      return;
    }
    const shareCode = toValue(options.shareCode);
    const documentId = toValue(options.documentId);
    if (!shareCode && !documentId) {
      options.notifyError?.('缺少文档标识，无法下载');
      return;
    }

    downloading.value = true;
    try {
      const blob = shareCode
        ? await options.api.documentPublicShareContent({
            code: shareCode,
            download: true,
            password: toValue(options.password),
          })
        : toValue(options.recycled ?? false)
          ? await options.api.documentRecycleDownload(documentId as string)
          : await options.api.documentDownload(documentId as string);
      options.save(blob, downloadName.value);
    } catch (caught) {
      options.notifyError?.(
        caught instanceof Error ? caught.message : '文档下载失败',
      );
    } finally {
      downloading.value = false;
    }
  }

  return { download, downloadName, downloading };
}
