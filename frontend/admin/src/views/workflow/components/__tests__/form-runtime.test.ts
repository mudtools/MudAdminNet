import { flushPromises } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import {
  registerFormUploadTask,
  waitForFormUploadTasks,
} from '../form-runtime';

vi.mock('@/views/workflow/components/form-controls', () => ({
  registerFormControls: vi.fn(),
}));

function deferred() {
  let resolve!: () => void;
  const promise = new Promise<void>((done) => {
    resolve = done;
  });
  return { promise, resolve };
}

describe('表单上传任务等待', () => {
  it('等待当前任务并继续等待上传过程中新增的任务', async () => {
    const root = document.createElement('div');
    const first = deferred();
    const second = deferred();
    registerFormUploadTask(root, first.promise);

    let completed = false;
    const waiting = waitForFormUploadTasks(root).then(() => {
      completed = true;
    });
    await flushPromises();
    expect(completed).toBe(false);

    registerFormUploadTask(root, second.promise);
    first.resolve();
    await flushPromises();
    expect(completed).toBe(false);

    second.resolve();
    await waiting;
    expect(completed).toBe(true);
  });

  it('按表单 DOM 根隔离，其他表单的上传不会阻塞当前表单', async () => {
    const currentRoot = document.createElement('div');
    const otherRoot = document.createElement('div');
    const otherUpload = deferred();
    registerFormUploadTask(otherRoot, otherUpload.promise);

    await expect(waitForFormUploadTasks(currentRoot)).resolves.toBeUndefined();
    otherUpload.resolve();
  });

  it('没有表单根时直接放行', async () => {
    await expect(waitForFormUploadTasks(null)).resolves.toBeUndefined();
  });
});
