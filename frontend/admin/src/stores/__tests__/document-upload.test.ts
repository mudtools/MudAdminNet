import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  DOCUMENT_UPLOAD_SCOPE,
  useDocumentUploadStore,
} from '../modules/document-upload';

const mocks = vi.hoisted(() => ({
  documentUpload: vi.fn(),
  success: vi.fn(),
}));

vi.mock('@/api/document', () => ({
  documentUpload: mocks.documentUpload,
}));

vi.mock('@/locales', () => ({
  $t: (key: string, params?: Record<string, unknown>) =>
    params ? `${key}:${JSON.stringify(params)}` : key,
}));

vi.mock('antdv-next', () => ({
  message: { success: mocks.success },
}));

function file(name: string, content = 'abc') {
  return new File([content], name, { type: 'application/pdf' });
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((res) => {
    resolve = res;
  });
  return { promise, resolve };
}

function flush() {
  return new Promise((resolve) => setTimeout(resolve, 0));
}

beforeEach(() => {
  vi.clearAllMocks();
  setActivePinia(createPinia());
});

describe('文档中心上传队列', () => {
  it('串行上传，名称默认取文件名去扩展名，进度写回任务并按批次提示成功', async () => {
    const store = useDocumentUploadStore();
    const first = deferred<void>();
    const second = deferred<void>();
    mocks.documentUpload
      .mockReturnValueOnce(first.promise)
      .mockReturnValueOnce(second.promise);
    const settled = vi.fn();
    store.onSettled(DOCUMENT_UPLOAD_SCOPE, settled);

    const running = store.enqueue(
      DOCUMENT_UPLOAD_SCOPE,
      [file('年度报告.v2.pdf'), file('README')],
      { categoryId: 'c1', tagIds: ['t1'] },
    );
    await flush();

    const tasks = store.tasksOf(DOCUMENT_UPLOAD_SCOPE);
    expect(tasks.map((task) => task.status)).toEqual(['uploading', 'queued']);
    expect(mocks.documentUpload).toHaveBeenCalledTimes(1);
    const firstPayload = mocks.documentUpload.mock.calls[0]?.[0] as any;
    expect(firstPayload.categoryId).toBe('c1');
    expect(firstPayload.name).toBe('年度报告.v2');
    expect(firstPayload.tagIds).toEqual(['t1']);

    const onProgress = mocks.documentUpload.mock.calls[0]?.[1] as (
      percent: number,
    ) => void;
    onProgress(60);
    expect(tasks[0]?.progress).toBe(60);

    first.resolve();
    await flush();
    expect(mocks.documentUpload).toHaveBeenCalledTimes(2);
    expect((mocks.documentUpload.mock.calls[1]?.[0] as any).name).toBe(
      'README',
    );
    expect(tasks[0]?.status).toBe('success');
    expect(tasks[0]?.progress).toBe(100);
    expect(tasks[1]?.status).toBe('uploading');

    second.resolve();
    await running;

    expect(tasks.every((task) => task.status === 'success')).toBe(true);
    expect(mocks.success).toHaveBeenCalledTimes(1);
    expect(mocks.success.mock.calls[0]?.[0]).toContain(
      'pages.document.list.uploadBatchSuccess',
    );
    expect(settled).toHaveBeenCalledWith(2);
  });

  it('失败重试沿用入队时固化的分类与标签', async () => {
    const store = useDocumentUploadStore();
    mocks.documentUpload
      .mockRejectedValueOnce(new Error('boom'))
      .mockResolvedValueOnce(undefined);
    const settled = vi.fn();
    store.onSettled(DOCUMENT_UPLOAD_SCOPE, settled);

    await store.enqueue(DOCUMENT_UPLOAD_SCOPE, [file('a.pdf')], {
      categoryId: 'c1',
      tagIds: ['t1'],
    });
    const failedTask = store.tasksOf(DOCUMENT_UPLOAD_SCOPE)[0];
    expect(failedTask?.status).toBe('failed');
    expect(failedTask?.error).toBe('boom');
    expect(settled).not.toHaveBeenCalled();

    await store.retry(DOCUMENT_UPLOAD_SCOPE, failedTask?.id ?? '');

    expect(store.tasksOf(DOCUMENT_UPLOAD_SCOPE)[0]?.status).toBe('success');
    expect(mocks.documentUpload).toHaveBeenCalledTimes(2);
    const retryPayload = mocks.documentUpload.mock.calls[1]?.[0] as any;
    expect(retryPayload.categoryId).toBe('c1');
    expect(retryPayload.tagIds).toEqual(['t1']);
    expect(settled).toHaveBeenCalledWith(1);
    expect(settled).toHaveBeenCalledTimes(1);
  });

  it('非 Error 失败回退本地化文案；整批失败不提示成功', async () => {
    const store = useDocumentUploadStore();
    mocks.documentUpload.mockRejectedValue('oops');

    await store.enqueue(DOCUMENT_UPLOAD_SCOPE, [file('a.pdf')], {
      categoryId: 'c1',
      tagIds: [],
    });

    const task = store.tasksOf(DOCUMENT_UPLOAD_SCOPE)[0];
    expect(task?.status).toBe('failed');
    expect(task?.error).toBe('pages.document.list.uploadFailed');
    expect(mocks.success).not.toHaveBeenCalled();
  });

  it('清除记录只移除已结束任务，空选择不触发上传', async () => {
    const store = useDocumentUploadStore();
    const runningTask = deferred<void>();
    mocks.documentUpload
      .mockRejectedValueOnce(new Error('boom'))
      .mockReturnValueOnce(runningTask.promise);

    await store.enqueue(DOCUMENT_UPLOAD_SCOPE, [], {
      categoryId: 'c1',
      tagIds: [],
    });
    expect(mocks.documentUpload).not.toHaveBeenCalled();

    const running = store.enqueue(
      DOCUMENT_UPLOAD_SCOPE,
      [file('a.pdf'), file('b.pdf')],
      { categoryId: 'c1', tagIds: [] },
    );
    await flush();
    expect(store.tasksOf(DOCUMENT_UPLOAD_SCOPE)[0]?.status).toBe('failed');

    store.clear(DOCUMENT_UPLOAD_SCOPE);
    expect(store.tasksOf(DOCUMENT_UPLOAD_SCOPE)).toHaveLength(1);
    expect(store.tasksOf(DOCUMENT_UPLOAD_SCOPE)[0]?.name).toBe('b.pdf');

    runningTask.resolve();
    await running;
    expect(store.tasksOf(DOCUMENT_UPLOAD_SCOPE)[0]?.status).toBe('success');
  });
});
