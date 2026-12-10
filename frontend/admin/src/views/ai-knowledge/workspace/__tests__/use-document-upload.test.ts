import { describe, expect, it, vi } from 'vitest';

import { useDocumentUpload } from '../use-document-upload';

function file(name: string) {
  return new File(['x'], name, { type: 'text/markdown' });
}

/** 等待内部 `void pump()` 的异步链跑完 */
function tick() {
  return new Promise((resolve) => setTimeout(resolve, 0));
}

function setup(overrides: Record<string, unknown> = {}) {
  const upload = vi.fn(async () => undefined);
  const onSettled = vi.fn();
  const message = { success: vi.fn() };
  const options = {
    message,
    onSettled,
    t: (key: string) => key,
    upload,
    ...overrides,
  };
  return { ...useDocumentUpload(options as never), message, onSettled, upload };
}

describe('文档上传队列', () => {
  it('串行上传并按顺序消费，成功后清空成功项', async () => {
    const order: string[] = [];
    const upload = vi.fn(async (item: File) => {
      order.push(item.name);
    });
    const { enqueue, results, onSettled, succeededCount, totalCount } = setup({
      upload,
    });

    await enqueue(file('a.md'));
    await enqueue(file('b.md'));

    expect(order).toEqual(['a.md', 'b.md']);
    expect(results.value).toHaveLength(0);
    expect(onSettled).toHaveBeenCalledTimes(2);
    // 批次统计：总数累计入队文件，成功数累计成功次数
    expect(totalCount.value).toBe(2);
    expect(succeededCount.value).toBe(2);
  });

  it('失败项保留并记录原因，可重试成功', async () => {
    const upload = vi
      .fn()
      .mockRejectedValueOnce(new Error('boom'))
      .mockResolvedValueOnce(undefined);
    const { enqueue, results, retry, succeededCount, totalCount } = setup({
      upload,
    });

    await enqueue(file('a.md'));
    expect(results.value).toHaveLength(1);
    expect(results.value[0]?.error).toBe('boom');
    expect(totalCount.value).toBe(1);
    expect(succeededCount.value).toBe(0);

    retry(0);
    await tick();
    expect(results.value).toHaveLength(0);
    expect(upload).toHaveBeenCalledTimes(2);
    expect(succeededCount.value).toBe(1);
  });

  it('清空记录同时复位批次统计', async () => {
    const { clear, enqueue, succeededCount, totalCount } = setup();

    await enqueue(file('a.md'));
    expect(totalCount.value).toBe(1);

    clear();
    expect(totalCount.value).toBe(0);
    expect(succeededCount.value).toBe(0);
  });

  it('疑似重复且用户放弃时不入队', async () => {
    const upload = vi.fn(async () => undefined);
    const confirmDuplicate = vi.fn(async () => false);
    const { enqueue } = setup({ confirmDuplicate, upload });

    await enqueue(file('a.md'));

    expect(confirmDuplicate).toHaveBeenCalledTimes(1);
    expect(upload).not.toHaveBeenCalled();
  });

  it('上传失败不触发列表刷新回调', async () => {
    const upload = vi.fn().mockRejectedValue(new Error('nope'));
    const { enqueue, onSettled } = setup({ upload });

    await enqueue(file('a.md'));

    expect(onSettled).not.toHaveBeenCalled();
  });
});
