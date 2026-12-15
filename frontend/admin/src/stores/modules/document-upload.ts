import { documentUpload } from '@/api/document';
import { $t } from '@/locales';
import { message } from 'antdv-next';
import { defineStore } from 'pinia';

import { createUploadQueue } from './upload-queue';

export interface DocumentUploadMeta {
  categoryId: string;
  tagIds: string[];
}

/** 文档中心上传队列固定使用一个 scope：关闭弹窗/离开列表都在后台继续 */
export const DOCUMENT_UPLOAD_SCOPE = 'document-center';

function documentNameOf(fileName: string) {
  return fileName.replace(/\.[^.]+$/, '') || fileName;
}

export const useDocumentUploadStore = defineStore('document-upload', () => {
  const queue = createUploadQueue<DocumentUploadMeta>({
    fallbackError: () => $t('pages.document.list.uploadFailed'),
    notifySuccess: (succeeded) => {
      message.success(
        $t('pages.document.list.uploadBatchSuccess', { count: succeeded }),
      );
    },
    upload: (_scope, task, onProgress) =>
      documentUpload(
        {
          categoryId: task.payload.categoryId,
          file: task.file,
          name: documentNameOf(task.file.name),
          tagIds: task.payload.tagIds,
        },
        onProgress,
      ),
  });

  return queue;
});
