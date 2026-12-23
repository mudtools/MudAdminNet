import { createApp, h, nextTick } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { useDocumentBlob } from '../use-document-blob';

const api = {
  documentPreview: vi.fn(),
  documentPublicShareContent: vi.fn(),
  documentRecyclePreview: vi.fn(),
};

let createObjectUrlSpy: ReturnType<typeof vi.fn>;
let revokeObjectUrlSpy: ReturnType<typeof vi.fn>;
let unmountFns: (() => void)[] = [];

function mountBlob(options: Parameters<typeof useDocumentBlob>[0]) {
  let result!: ReturnType<typeof useDocumentBlob>;
  const app = createApp({
    setup() {
      result = useDocumentBlob(options);
      return () => h('div');
    },
  });
  app.mount(document.createElement('div'));
  const unmount = () => app.unmount();
  unmountFns.push(unmount);
  return { result, unmount };
}

beforeEach(() => {
  vi.clearAllMocks();
  unmountFns = [];
  createObjectUrlSpy = vi.fn(() => 'blob:preview-1');
  revokeObjectUrlSpy = vi.fn();
  URL.createObjectURL =
    createObjectUrlSpy as unknown as typeof URL.createObjectURL;
  URL.revokeObjectURL =
    revokeObjectUrlSpy as unknown as typeof URL.revokeObjectURL;
});

afterEach(() => {
  for (const unmount of unmountFns) {
    unmount();
  }
  vi.restoreAllMocks();
});

async function settle() {
  await nextTick();
  await Promise.resolve();
  await nextTick();
}

describe('useDocumentBlob 字节加载', () => {
  it('提供自定义 loadBlob 时优先走自定义实现，不依赖 api 与 documentId，卸载时释放地址', async () => {
    const custom = new Blob(['knowledge']);
    const loadBlob = vi.fn(async () => custom);
    const { result, unmount } = mountBlob({ loadBlob });

    await settle();

    expect(loadBlob).toHaveBeenCalledTimes(1);
    expect(api.documentPreview).not.toHaveBeenCalled();
    expect(result.blob.value).toBe(custom);
    expect(result.objectUrl.value).toBe('blob:preview-1');
    expect(result.error.value).toBe('');
    expect(result.loading.value).toBe(false);

    unmount();
    expect(revokeObjectUrlSpy).toHaveBeenCalledWith('blob:preview-1');
  });

  it('未提供 loadBlob 时按普通 / 回收站分支调用文档接口', async () => {
    api.documentPreview.mockResolvedValue(new Blob(['doc']));
    api.documentRecyclePreview.mockResolvedValue(new Blob(['recycle']));

    const { result } = mountBlob({ api, documentId: '42' });
    await settle();
    expect(api.documentPreview).toHaveBeenCalledWith('42');
    expect(result.error.value).toBe('');

    mountBlob({ api, documentId: '42', recycled: true });
    await settle();
    expect(api.documentRecyclePreview).toHaveBeenCalledWith('42');
  });

  it('自定义 loadBlob 失败时写入错误文案且不生成地址', async () => {
    const { result } = mountBlob({
      loadBlob: async () => {
        throw new Error('源文档不可下载');
      },
    });

    await settle();

    expect(result.error.value).toBe('源文档不可下载');
    expect(result.objectUrl.value).toBe('');
    expect(result.loading.value).toBe(false);
  });
});
