import { ref } from 'vue';

export type UploadTaskStatus = 'failed' | 'queued' | 'success' | 'uploading';

/** 单个上传任务：失败项保留文件引用与原因，供重试与展示 */
export interface UploadTask<TPayload = unknown> {
  error?: string;
  file: File;
  id: string;
  name: string;
  payload: TPayload;
  progress: number;
  size: number;
  status: UploadTaskStatus;
}

interface UploadQueue<TPayload> {
  running: boolean;
  tasks: UploadTask<TPayload>[];
}

export interface UploadQueueOptions<TPayload> {
  /** 非 Error 异常时的兜底失败原因 */
  fallbackError: () => string;
  /** 一次消费批次至少成功一个文件后的成功提示 */
  notifySuccess: (succeeded: number) => void;
  /** upload 抛错视为该文件失败，不中断同批后续任务 */
  upload: (
    scope: string,
    task: UploadTask<TPayload>,
    onProgress: (percent: number) => void,
  ) => Promise<unknown>;
}

type SettledHandler = (succeeded: number) => void;

let taskSeq = 0;
const emptyTasks: UploadTask<any>[] = [];

/** 排队中与上传中的任务数，供入口按钮展示后台进度 */
export function countActiveTasks(tasks: UploadTask<any>[]): number {
  return tasks.filter(
    (task) => task.status === 'queued' || task.status === 'uploading',
  ).length;
}

/**
 * 上传队列引擎：按 scope 隔离、串行消费。
 * 状态放在 store 而不是组件闭包里：关闭弹窗、切换 Tab/页面都不会中断后台上传。
 */
export function createUploadQueue<TPayload = undefined>(
  options: UploadQueueOptions<TPayload>,
) {
  const queues = ref<Record<string, UploadQueue<TPayload>>>({});
  const settledHandlers = new Map<string, Set<SettledHandler>>();

  function queueOf(scope: string): UploadQueue<TPayload> {
    let queue = queues.value[scope];
    if (!queue) {
      queue = { running: false, tasks: [] };
      queues.value[scope] = queue;
    }
    return queue;
  }

  function tasksOf(scope: string): UploadTask<TPayload>[] {
    return queues.value[scope]?.tasks ?? (emptyTasks as UploadTask<TPayload>[]);
  }

  async function pump(scope: string) {
    const queue = queues.value[scope];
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
          await options.upload(scope, task, (percent) => {
            task.progress = percent;
          });
          task.status = 'success';
          task.progress = 100;
          succeeded += 1;
        } catch (caught) {
          task.status = 'failed';
          task.error =
            caught instanceof Error ? caught.message : options.fallbackError();
        }
      }
    } finally {
      queue.running = false;
      if (succeeded > 0) {
        options.notifySuccess(succeeded);
        for (const handler of settledHandlers.get(scope) ?? []) {
          try {
            handler(succeeded);
          } catch {
            // 订阅方（列表刷新）异常不能影响队列收尾
          }
        }
      }
      // 收尾窗口内又有文件入队时继续消费，避免漏传
      if (queue.tasks.some((item) => item.status === 'queued')) {
        void pump(scope);
      }
    }
  }

  function enqueue(scope: string, files: File[], payload?: TPayload) {
    if (files.length === 0) {
      return Promise.resolve();
    }
    const queue = queueOf(scope);
    for (const file of files) {
      taskSeq += 1;
      queue.tasks.push({
        file,
        id: `upload-task-${taskSeq}`,
        name: file.name,
        payload: payload as TPayload,
        progress: 0,
        size: file.size,
        status: 'queued',
      });
    }
    return pump(scope);
  }

  function retry(scope: string, taskId: string) {
    const task = queues.value[scope]?.tasks.find((item) => item.id === taskId);
    if (!task || task.status !== 'failed') {
      return Promise.resolve();
    }
    task.status = 'queued';
    task.progress = 0;
    task.error = undefined;
    return pump(scope);
  }

  /** 清除已结束（成功 / 失败）的任务，不影响排队中与上传中的任务 */
  function clear(scope: string) {
    const queue = queues.value[scope];
    if (!queue) {
      return;
    }
    queue.tasks = queue.tasks.filter(
      (task) => task.status === 'queued' || task.status === 'uploading',
    );
  }

  /** 订阅批次完成（本次消费至少成功一个文件）；返回取消订阅函数 */
  function onSettled(scope: string, handler: SettledHandler): () => void {
    let handlers = settledHandlers.get(scope);
    if (!handlers) {
      handlers = new Set();
      settledHandlers.set(scope, handlers);
    }
    handlers.add(handler);
    return () => {
      handlers.delete(handler);
      if (handlers.size === 0) {
        settledHandlers.delete(scope);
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
}
