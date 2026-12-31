import { nextTick, watch } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { resolveAttachmentKind, useAiAttachments } from '../attachments';

const { uploadMock } = vi.hoisted(() => ({ uploadMock: vi.fn() }));

function fileFor(name: string, type = '') {
  return new File(['content'], name, { type });
}

describe('resolveAttachmentKind', () => {
  it('按扩展名区分图片与文档', () => {
    expect(resolveAttachmentKind('a.PNG')).toBe('image');
    expect(resolveAttachmentKind('报告.docx')).toBe('text');
    expect(resolveAttachmentKind('setup.exe')).toBeNull();
  });
});

describe('useAiAttachments', () => {
  beforeEach(() => {
    uploadMock.mockReset();
  });

  it('上传成功后记录 ossId 并转成请求附件', async () => {
    uploadMock.mockResolvedValue({
      ossId: '1761400000000020000',
      fileName: '报告.docx',
      url: 'https://cdn/x',
    });
    const store = useAiAttachments(uploadMock);

    const added = await store.add(fileFor('报告.docx'), 5);

    expect(added).toBe(true);
    expect(store.items.value[0]?.status).toBe('ready');
    expect(store.toRequestAttachments()).toEqual([
      {
        kind: 'text',
        ossId: '1761400000000020000',
        name: '报告.docx',
        mimeType: null,
      },
    ]);
  });

  it('不支持的扩展名不触发上传', async () => {
    const store = useAiAttachments(uploadMock);

    const added = await store.add(fileFor('setup.exe'), 5);

    expect(added).toBe(false);
    expect(uploadMock).not.toHaveBeenCalled();
    expect(store.items.value[0]?.status).toBe('error');
  });

  it('超过数量上限时拒绝且不加入列表', async () => {
    uploadMock.mockResolvedValue({
      ossId: '1',
      fileName: 'a.txt',
      url: 'https://cdn/a',
    });
    const store = useAiAttachments(uploadMock);

    expect(await store.add(fileFor('a.txt'), 1)).toBe(true);
    expect(await store.add(fileFor('b.txt'), 1)).toBe(false);
    expect(
      store.items.value.filter((item) => item.status !== 'error'),
    ).toHaveLength(1);
  });

  it('上传失败标记为 error 且不产生可发送附件', async () => {
    uploadMock.mockRejectedValue(new Error('网络异常'));
    const store = useAiAttachments(uploadMock);

    const added = await store.add(fileFor('a.txt'), 5);

    expect(added).toBe(false);
    expect(store.items.value[0]?.error).toBe('网络异常');
    expect(store.toRequestAttachments()).toEqual([]);
  });

  it('超过 10MB 的文件应被拦截且不上传', async () => {
    const store = useAiAttachments(uploadMock);

    const added = await store.add(
      new File([new ArrayBuffer(10 * 1024 * 1024 + 1)], '大文件.pdf'),
      5,
    );

    expect(added).toBe(false);
    expect(uploadMock).not.toHaveBeenCalled();
    expect(store.items.value[0]?.error).toContain('10MB');
  });

  it('图片超过 4 张应被拦截', async () => {
    uploadMock.mockResolvedValue({
      ossId: '1',
      fileName: 'a.png',
      url: 'https://cdn/a.png',
    });
    const store = useAiAttachments(uploadMock);

    for (let index = 0; index < 4; index += 1) {
      expect(await store.add(fileFor(`a${index}.png`, 'image/png'), 10)).toBe(
        true,
      );
    }

    expect(await store.add(fileFor('第五张.png', 'image/png'), 10)).toBe(false);
    expect(store.items.value.at(-1)?.error).toContain('4 张图片');
  });

  it('上传过程中回调进度，完成后置 100', async () => {
    uploadMock.mockImplementation(
      async (
        _file: File,
        onProgress?: (percent: number) => void,
      ): Promise<{ fileName: string; ossId: string; url: string }> => {
        onProgress?.(42);
        return { ossId: '1', fileName: 'a.txt', url: 'https://cdn/a' };
      },
    );
    const store = useAiAttachments(uploadMock);

    await store.add(fileFor('a.txt'), 5);

    expect(uploadMock).toHaveBeenCalledWith(
      expect.any(File),
      expect.any(Function),
    );
    expect(store.items.value[0]?.progress).toBe(100);
    expect(store.items.value[0]?.status).toBe('ready');
  });

  it('上传失败后保留原文件，retry 可原地重传', async () => {
    uploadMock.mockRejectedValueOnce(new Error('网络异常'));
    const store = useAiAttachments(uploadMock);

    expect(await store.add(fileFor('a.txt'), 5)).toBe(false);
    const failed = store.items.value[0];
    expect(failed?.status).toBe('error');
    expect(failed?.file).toBeDefined();

    uploadMock.mockResolvedValue({
      ossId: '1',
      fileName: 'a.txt',
      url: 'https://cdn/a',
    });
    expect(failed).toBeDefined();
    expect(await store.retry(failed?.uid ?? '')).toBe(true);
    expect(store.items.value[0]?.status).toBe('ready');
    expect(store.toRequestAttachments()).toHaveLength(1);
  });

  it('retry 对已成功或已移除的条目无效', async () => {
    uploadMock.mockResolvedValue({
      ossId: '1',
      fileName: 'a.txt',
      url: 'https://cdn/a',
    });
    const store = useAiAttachments(uploadMock);
    await store.add(fileFor('a.txt'), 5);

    const uid = store.items.value[0]?.uid ?? '';
    expect(await store.retry(uid)).toBe(false);
    expect(await store.retry('missing')).toBe(false);
  });

  it('上传过程中的状态与进度变化应触发响应式更新（不得改裸对象）', async () => {
    let resolveUpload:
      | ((value: { fileName: string; ossId: string; url: string }) => void)
      | undefined;
    let reportProgress: ((percent: number) => void) | undefined;
    uploadMock.mockImplementation(
      (
        _file: File,
        onProgress?: (percent: number) => void,
      ): Promise<{ fileName: string; ossId: string; url: string }> => {
        reportProgress = onProgress;
        return new Promise((resolve) => {
          resolveUpload = resolve;
        });
      },
    );
    const store = useAiAttachments(uploadMock);
    const progressChanges: (number | undefined)[] = [];
    const readyChanges: number[] = [];
    const uploadingChanges: boolean[] = [];
    watch(
      () => store.items.value[0]?.progress,
      (value) => progressChanges.push(value),
      { flush: 'sync' },
    );
    watch(
      store.ready,
      (items) => readyChanges.push(items.length),
      { flush: 'sync' },
    );
    watch(
      store.uploading,
      (value) => uploadingChanges.push(value),
      { flush: 'sync' },
    );

    const pending = store.add(fileFor('进度.txt'), 5);
    await nextTick();
    reportProgress?.(42);
    await nextTick();
    expect(progressChanges).toEqual([0, 42]);
    expect(store.uploading.value).toBe(true);
    expect(store.ready.value).toHaveLength(0);

    resolveUpload?.({ ossId: '1', fileName: '进度.txt', url: 'https://cdn/a' });
    await expect(pending).resolves.toBe(true);
    await nextTick();
    expect(progressChanges.at(-1)).toBe(100);
    expect(store.uploading.value).toBe(false);
    expect(store.ready.value).toHaveLength(1);
    expect(readyChanges.at(-1)).toBe(1);
    expect(uploadingChanges.at(-1)).toBe(false);
  });

  it('移除与清空', async () => {
    uploadMock.mockResolvedValue({
      ossId: '1',
      fileName: 'a.txt',
      url: 'https://cdn/a',
    });
    const store = useAiAttachments(uploadMock);
    await store.add(fileFor('a.txt'), 5);

    const first = store.items.value[0];
    expect(first).toBeDefined();
    if (first) {
      store.remove(first.uid);
    }
    expect(store.items.value).toHaveLength(0);

    await store.add(fileFor('b.txt'), 5);
    store.clear();
    expect(store.items.value).toHaveLength(0);
  });
});
