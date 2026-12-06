import { ref } from 'vue';

/** 单个上传任务结果；失败项保留文件引用供重试，不直接丢弃 */
export interface UploadTaskResult {
  error?: string;
  file: File;
  name: string;
  status: 'failed' | 'success';
}

export interface UseDocumentUploadDeps {
  /** 单文件上传；抛错即视为该文件失败 */
  upload: (file: File) => Promise<unknown>;
  /** 队列全部消费完且至少成功一个时回调（用于刷新列表与摘要） */
  onSettled?: (succeeded: number) => Promise<void> | void;
  /** 疑似重复文件确认；返回 false 表示放弃入队 */
  confirmDuplicate?: (file: File) => Promise<boolean>;
  t: (key: string, params?: Record<string, unknown>) => string;
  message: {
    success: (content: string) => void;
  };
}

/**
 * 串行上传队列（抽屉时代 `pumpUploads` 的等价实现，抽出来便于单测）。
 *
 * 设计要点：同一时刻只有一个 File 在传；失败项留在 `results` 里供重试；
 * 全部消费完后把成功项从结果里摘掉（成功项已进列表，无需再提示）。
 */
export function useDocumentUpload(deps: UseDocumentUploadDeps) {
  const uploading = ref(false);
  const pendingCount = ref(0);
  const results = ref<UploadTaskResult[]>([]);
  /** 本批次累计入队文件数 */
  const totalCount = ref(0);
  /** 本批次累计成功数（失败重试成功后同样累加） */
  const succeededCount = ref(0);
  const pending: File[] = [];
  let running = false;

  async function pump() {
    if (running) {
      return;
    }
    running = true;
    uploading.value = true;
    let succeeded = 0;
    try {
      while (pending.length > 0) {
        const file = pending.shift();
        pendingCount.value = pending.length;
        if (!file) {
          continue;
        }
        try {
          await deps.upload(file);
          results.value.push({ file, name: file.name, status: 'success' });
          succeeded += 1;
          succeededCount.value += 1;
        } catch (caught) {
          results.value.push({
            error:
              caught instanceof Error
                ? caught.message
                : deps.t('pages.system.aiKnowledge.uploadFailed'),
            file,
            name: file.name,
            status: 'failed',
          });
        }
      }
      if (succeeded > 0) {
        // 成功项已刷新进列表，记录面板只保留失败项供重试
        results.value = results.value.filter(
          (task) => task.status === 'failed',
        );
        deps.message.success(
          deps.t('pages.system.aiKnowledge.uploadSuccess', {
            count: succeeded,
          }),
        );
        await deps.onSettled?.(succeeded);
      }
    } finally {
      running = false;
      uploading.value = false;
      // 兜底：退出循环后若期间又有文件入队（标志复位窗口），继续消费，避免漏传
      if (pending.length > 0) {
        void pump();
      }
    }
  }

  /** 入队并立即开始消费；疑似重复由 `confirmDuplicate` 决定去留 */
  async function enqueue(file: File) {
    if (deps.confirmDuplicate && !(await deps.confirmDuplicate(file))) {
      return;
    }
    totalCount.value += 1;
    pending.push(file);
    pendingCount.value = pending.length;
    await pump();
  }

  function retry(index: number) {
    const task = results.value[index];
    if (!task) {
      return;
    }
    results.value.splice(index, 1);
    pending.push(task.file);
    pendingCount.value = pending.length;
    void pump();
  }

  function clear() {
    results.value = [];
    totalCount.value = 0;
    succeededCount.value = 0;
  }

  return {
    clear,
    enqueue,
    pendingCount,
    results,
    retry,
    succeededCount,
    totalCount,
    uploading,
  };
}
