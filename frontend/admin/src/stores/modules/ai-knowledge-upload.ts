import type { AiKnowledgeOcrMode } from '@/api/ai/knowledge/model';

import { ref } from 'vue';

import { aiKnowledgeUpload } from '@/api/ai/knowledge';
import { $t } from '@/locales';
import { message } from 'antdv-next';
import { defineStore } from 'pinia';

export type UploadTaskStatus = 'failed' | 'queued' | 'success' | 'uploading';

/** 单个上传任务：失败项保留文件引用与原因，供重试与展示 */
export interface UploadTask {
  error?: string;
  file: File;
  id: string;
  name: string;
  ocrMode?: AiKnowledgeOcrMode;
  progress: number;
  size: number;
  status: UploadTaskStatus;
}

interface UploadQueue {
  running: boolean;
  tasks: UploadTask[];
}

type SettledHandler = (succeeded: number) => void;

let taskSeq = 0;
const emptyTasks: UploadTask[] = [];

/**
 * 知识库文档上传队列（按 knowledgeId 隔离）。
 * 状态放在 store 而不是组件闭包里：关闭弹窗、切换 Tab/页面都不会中断后台串行上传。
 */
export const useAiKnowledgeUploadStore = defineStore(
  'ai-knowledge-upload',
  () => {
    const queues = ref<Record<string, UploadQueue>>({});
    const settledHandlers = new Map<string, Set<SettledHandler>>();

    function queueOf(knowledgeId: string): UploadQueue {
      let queue = queues.value[knowledgeId];
      if (!queue) {
        queue = { running: false, tasks: [] };
        queues.value[knowledgeId] = queue;
      }
      return queue;
    }

    function tasksOf(knowledgeId: string): UploadTask[] {
      return queues.value[knowledgeId]?.tasks ?? emptyTasks;
    }

    async function pump(knowledgeId: string) {
      const queue = queues.value[knowledgeId];
      if (!queue || queue.running) {
        return;
      }
      queue.running = true;
      let succeeded = 0;
      try {
        for (;;) {
          const task = queue.tasks.find((item) => item.status === 'queued');
          if (!task) {
            break;
          }
          task.status = 'uploading';
          task.progress = 0;
          task.error = undefined;
          try {
            await aiKnowledgeUpload(
              knowledgeId,
              task.file,
              task.ocrMode,
              (percent) => {
                task.progress = percent;
              },
            );
            task.status = 'success';
            task.progress = 100;
            succeeded += 1;
          } catch (caught) {
            task.status = 'failed';
            task.error =
              caught instanceof Error
                ? caught.message
                : $t('pages.ai.knowledge.uploadFailed');
          }
        }
      } finally {
        queue.running = false;
        if (succeeded > 0) {
          message.success(
            $t('pages.ai.knowledge.uploadSuccess', { count: succeeded }),
          );
          for (const handler of settledHandlers.get(knowledgeId) ?? []) {
            try {
              handler(succeeded);
            } catch {
              // 订阅方（列表刷新）异常不能影响队列收尾
            }
          }
        }
        // 收尾窗口内又有文件入队时继续消费，避免漏传
        if (queue.tasks.some((item) => item.status === 'queued')) {
          void pump(knowledgeId);
        }
      }
    }

    function enqueue(
      knowledgeId: string,
      files: File[],
      ocrMode?: AiKnowledgeOcrMode,
    ) {
      if (files.length === 0) {
        return Promise.resolve();
      }
      const queue = queueOf(knowledgeId);
      for (const file of files) {
        taskSeq += 1;
        queue.tasks.push({
          file,
          id: `upload-task-${taskSeq}`,
          name: file.name,
          ocrMode,
          progress: 0,
          size: file.size,
          status: 'queued',
        });
      }
      return pump(knowledgeId);
    }

    function retry(knowledgeId: string, taskId: string) {
      const task = queues.value[knowledgeId]?.tasks.find(
        (item) => item.id === taskId,
      );
      if (!task || task.status !== 'failed') {
        return Promise.resolve();
      }
      task.status = 'queued';
      task.progress = 0;
      task.error = undefined;
      return pump(knowledgeId);
    }

    /** 清除已结束（成功 / 失败）的任务，不影响排队中与上传中的任务 */
    function clear(knowledgeId: string) {
      const queue = queues.value[knowledgeId];
      if (!queue) {
        return;
      }
      queue.tasks = queue.tasks.filter(
        (task) => task.status === 'queued' || task.status === 'uploading',
      );
    }

    /** 订阅批次完成（本次消费至少成功一个文件）；返回取消订阅函数 */
    function onSettled(
      knowledgeId: string,
      handler: SettledHandler,
    ): () => void {
      let handlers = settledHandlers.get(knowledgeId);
      if (!handlers) {
        handlers = new Set();
        settledHandlers.set(knowledgeId, handlers);
      }
      handlers.add(handler);
      return () => {
        handlers.delete(handler);
        if (handlers.size === 0) {
          settledHandlers.delete(knowledgeId);
        }
      };
    }

    return {
      clear,
      enqueue,
      onSettled,
      retry,
      tasksOf,
    };
  },
);
