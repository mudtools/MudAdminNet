import type { AiKnowledgeOcrMode } from '@/api/ai/knowledge/model';

import { aiKnowledgeUpload } from '@/api/ai/knowledge';
import { $t } from '@/locales';
import { message } from 'antdv-next';
import { defineStore } from 'pinia';

import { createUploadQueue } from './upload-queue';

export type { UploadTask, UploadTaskStatus } from './upload-queue';

/**
 * 知识库文档上传队列（按 knowledgeId 隔离）。
 * 队列状态由公共引擎持有，关闭弹窗、切换 Tab/页面都不会中断后台串行上传。
 */
export const useAiKnowledgeUploadStore = defineStore(
  'ai-knowledge-upload',
  () => {
    const queue = createUploadQueue<AiKnowledgeOcrMode | undefined>({
      fallbackError: () => $t('pages.ai.knowledge.uploadFailed'),
      notifySuccess: (succeeded) => {
        message.success(
          $t('pages.ai.knowledge.uploadSuccess', { count: succeeded }),
        );
      },
      upload: (knowledgeId, task, onProgress) =>
        aiKnowledgeUpload(knowledgeId, task.file, task.payload, onProgress),
    });

    return queue;
  },
);
