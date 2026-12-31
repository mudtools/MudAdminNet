import type { MaybeRefOrGetter } from 'vue';

import type { DocumentApi } from '../api/index.js';

import { computed, ref, toValue } from 'vue';

import {
  documentDownloadName,
  extractDocumentSuffix,
} from '@mud/foundation/document';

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
  const suffix = extractDocumentSuffix(fileName, fileSuffix);
  const name = fileName?.trim() || `document.${suffix || 'bin'}`;
  return documentDownloadName(name, suffix);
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
    const source = shareCode
      ? ({ code: shareCode, kind: 'share' } as const)
      : documentId
        ? ({
            id: documentId,
            kind: toValue(options.recycled ?? false)
              ? ('recycle' as const)
              : ('document' as const),
          } as const)
        : null;
    if (!source) {
      options.notifyError?.('缺少文档标识，无法下载');
      return;
    }

    downloading.value = true;
    try {
      const blob =
        source.kind === 'share'
          ? await options.api.documentPublicShareContent({
              code: source.code,
              download: true,
              password: toValue(options.password),
            })
          : source.kind === 'recycle'
            ? await options.api.documentRecycleDownload(source.id)
            : await options.api.documentDownload(source.id);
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
