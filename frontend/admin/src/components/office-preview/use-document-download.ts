import type { MaybeRefOrGetter } from 'vue';

import { computed, ref, toValue } from 'vue';

import {
  documentDownload,
  documentPublicShareContent,
  documentRecycleDownload,
} from '@/api/document';
import { downloadFileFromBlob } from '@/utils/download';

interface UseDocumentDownloadOptions {
  documentId?: MaybeRefOrGetter<null | string | undefined>;
  fileName?: MaybeRefOrGetter<string | undefined>;
  fileSuffix?: MaybeRefOrGetter<string | undefined>;
  password?: MaybeRefOrGetter<null | string | undefined>;
  recycled?: MaybeRefOrGetter<boolean>;
  shareCode?: MaybeRefOrGetter<null | string | undefined>;
}

/** 补全扩展名，避免后端返回的文件名缺少后缀时保存成无类型文件。 */
function normalizeDownloadName(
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

/**
 * 文档下载：预览弹窗标题栏的下载按钮复用同一套接口分支
 * （匿名分享 → 回收站 → 普通文档）。
 */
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
      window.message?.error('缺少文档标识，无法下载');
      return;
    }

    downloading.value = true;
    try {
      const blob = shareCode
        ? await documentPublicShareContent({
            code: shareCode,
            download: true,
            password: toValue(options.password),
          })
        : toValue(options.recycled ?? false)
          ? await documentRecycleDownload(documentId as string)
          : await documentDownload(documentId as string);
      downloadFileFromBlob({
        fileName: downloadName.value,
        source: blob,
      });
    } catch (caught) {
      window.message?.error(
        caught instanceof Error ? caught.message : '文档下载失败',
      );
    } finally {
      downloading.value = false;
    }
  }

  return { download, downloadName, downloading };
}
