import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useAiKnowledgeUploadStore } from '../modules/ai-knowledge-upload';

const mocks = vi.hoisted(() => ({
  aiKnowledgeUpload: vi.fn(),
  success: vi.fn(),
}));

vi.mock('@/api/ai/knowledge', () => ({
  aiKnowledgeUpload: mocks.aiKnowledgeUpload,
}));

vi.mock('@/locales', () => ({
  $t: (key: string, params?: Record<string, unknown>) =>
    params ? `${key}:${JSON.stringify(params)}` : key,
}));

vi.mock('antdv-next', () => ({
  message: { success: mocks.success },
}));

function file(name: string) {
  return new File(['abc'], name, { type: 'text/markdown' });
}

function deferred<T>() {
  let reject!: (reason?: unknown) => void;
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, reject, resolve };
}

function flush() {
  return new Promise((resolve) => setTimeout(resolve, 0));
}

beforeEach(() => {
  vi.clearAllMocks();
  setActivePinia(createPinia());
});

describe('知识库文档上传队列', () => {
  it('同一知识库串行消费，进度回调写回任务并按批次提示成功', async () => {
    const store = useAiKnowledgeUploadStore();
    const first = deferred<void>();
    const second = deferred<void>();
    mocks.aiKnowledgeUpload
      .mockReturnValueOnce(first.promise)
      .mockReturnValueOnce(second.promise);
    const settled = vi.fn();
    const unsubscribe = store.onSettled('kb1', settled);

    const running = store.enqueue(
      'kb1',
      [file('a.md'), file('b.md')],
      'Enhanced',
    );
    await flush();

    const tasks = store.tasksOf('kb1');
    expect(tasks.map((task) => task.status)).toEqual(['uploading', 'queued']);
    expect(mocks.aiKnowledgeUpload).toHaveBeenCalledTimes(1);
    expect(mocks.aiKnowledgeUpload.mock.calls[0]?.[0]).toBe('kb1');
    expect(mocks.aiKnowledgeUpload.mock.calls[0]?.[2]).toBe('Enhanced');

    const onProgress = mocks.aiKnowledgeUpload.mock.calls[0]?.[3] as (
      percent: number,
    ) => void;
    onProgress(40);
    expect(tasks[0]?.progress).toBe(40);

    first.resolve();
    await flush();
    expect(mocks.aiKnowledgeUpload).toHaveBeenCalledTimes(2);
    expect(tasks[0]?.status).toBe('success');
    expect(tasks[0]?.progress).toBe(100);
    expect(tasks[1]?.status).toBe('uploading');

    second.resolve();
    await running;

    expect(tasks.every((task) => task.status === 'success')).toBe(true);
    expect(mocks.success).toHaveBeenCalledTimes(1);
    expect(mocks.success.mock.calls[0]?.[0]).toContain(
      'pages.ai.knowledge.uploadSuccess',
    );
    expect(settled).toHaveBeenCalledWith(2);
    unsubscribe();
  });

  it('失败任务保留原因，重试成功后再次通知批次回调', async () => {
    const store = useAiKnowledgeUploadStore();
    mocks.aiKnowledgeUpload
      .mockRejectedValueOnce(new Error('boom'))
      .mockResolvedValueOnce(undefined)
      .mockResolvedValueOnce(undefined);
    const settled = vi.fn();
    store.onSettled('kb1', settled);

    await store.enqueue('kb1', [file('a.md'), file('b.md')]);

    const tasks = store.tasksOf('kb1');
    const failedTask = tasks[0];
    expect(failedTask?.status).toBe('failed');
    expect(failedTask?.error).toBe('boom');
    expect(tasks[1]?.status).toBe('success');
    expect(settled).toHaveBeenCalledWith(1);

    await store.retry('kb1', failedTask?.id ?? '');

    expect(tasks[0]?.status).toBe('success');
    expect(tasks[0]?.error).toBeUndefined();
    expect(mocks.aiKnowledgeUpload).toHaveBeenCalledTimes(3);
    expect(settled).toHaveBeenCalledTimes(2);
    expect(settled).toHaveBeenLastCalledWith(1);
  });

  it('整批全部失败时不提示成功也不触发列表刷新回调', async () => {
    const store = useAiKnowledgeUploadStore();
    mocks.aiKnowledgeUpload.mockRejectedValue(new Error('nope'));
    const settled = vi.fn();
    store.onSettled('kb1', settled);

    await store.enqueue('kb1', [file('a.md')]);

    expect(store.tasksOf('kb1')[0]?.status).toBe('failed');
    expect(settled).not.toHaveBeenCalled();
    expect(mocks.success).not.toHaveBeenCalled();
  });

  it('入队时固化解析档位，后续切换不影响已排队任务', async () => {
    const store = useAiKnowledgeUploadStore();
    const first = deferred<void>();
    const second = deferred<void>();
    mocks.aiKnowledgeUpload
      .mockReturnValueOnce(first.promise)
      .mockReturnValueOnce(second.promise);

    const running = store.enqueue('kb1', [file('a.md')], 'Basic');
    await flush();
    void store.enqueue('kb1', [file('b.md')], 'Vision');

    first.resolve();
    await flush();
    second.resolve();
    await running;

    expect(mocks.aiKnowledgeUpload.mock.calls[0]?.[2]).toBe('Basic');
    expect(mocks.aiKnowledgeUpload.mock.calls[1]?.[2]).toBe('Vision');
  });

  it('清除记录只移除已结束任务，进行中的任务继续消费', async () => {
    const store = useAiKnowledgeUploadStore();
    const runningTask = deferred<void>();
    mocks.aiKnowledgeUpload
      .mockRejectedValueOnce(new Error('boom'))
      .mockReturnValueOnce(runningTask.promise);

    const running = store.enqueue('kb1', [file('a.md'), file('b.md')]);
    await flush();

    const tasks = store.tasksOf('kb1');
    expect(tasks[0]?.status).toBe('failed');
    expect(tasks[1]?.status).toBe('uploading');

    store.clear('kb1');
    expect(store.tasksOf('kb1')).toHaveLength(1);
    expect(store.tasksOf('kb1')[0]?.name).toBe('b.md');

    runningTask.resolve();
    await running;
    expect(store.tasksOf('kb1')[0]?.status).toBe('success');
  });

  it('不同知识库队列互不干扰，空选择不触发上传', async () => {
    const store = useAiKnowledgeUploadStore();
    mocks.aiKnowledgeUpload.mockResolvedValue(undefined);

    await store.enqueue('kb1', []);
    expect(mocks.aiKnowledgeUpload).not.toHaveBeenCalled();

    await store.enqueue('kb1', [file('a.md')]);
    await store.enqueue('kb2', [file('b.md')]);

    expect(store.tasksOf('kb1')).toHaveLength(1);
    expect(store.tasksOf('kb2')).toHaveLength(1);
    expect(store.tasksOf('kb2')[0]?.name).toBe('b.md');
    expect(store.tasksOf('missing')).toHaveLength(0);
  });
});
