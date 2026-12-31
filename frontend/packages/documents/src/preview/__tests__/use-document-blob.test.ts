import { createApp, h, nextTick, ref } from 'vue';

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

interface Deferred<T> {
  promise: Promise<T>;
  reject: (reason?: unknown) => void;
  resolve: (value: T) => void;
}

function deferred<T>(): Deferred<T> {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, reject, resolve };
}

function mountBlob(options: Parameters<typeof useDocumentBlob>[0]) {
  let result!: ReturnType<typeof useDocumentBlob>;
  const app = createApp({
    setup() {
      result = useDocumentBlob(options);
      return () => h('div');
    },
  });
  const container = document.createElement('div');
  app.mount(container);
  const unmount = () => {
    app.unmount();
    container.remove();
  };
  unmountFns.push(unmount);
  return { result, unmount };
}

beforeEach(() => {
  vi.resetAllMocks();
  unmountFns = [];
  createObjectUrlSpy = vi.fn(() => 'blob:preview-1');
  revokeObjectUrlSpy = vi.fn();
  vi.stubGlobal('URL', {
    ...URL,
    createObjectURL: createObjectUrlSpy,
    revokeObjectURL: revokeObjectUrlSpy,
  });
});

afterEach(() => {
  for (const unmount of unmountFns) {
    unmount();
  }
  vi.unstubAllGlobals();
});

async function settle() {
  for (let index = 0; index < 4; index += 1) {
    await Promise.resolve();
    await nextTick();
  }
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

  it('分享码优先调用公开分享内容接口并透传密码', async () => {
    api.documentPublicShareContent.mockResolvedValue(new Blob(['share']));
    const { result } = mountBlob({
      api,
      password: 'pwd',
      shareCode: 'SC-1',
    });
    await settle();

    expect(api.documentPublicShareContent).toHaveBeenCalledWith({
      code: 'SC-1',
      download: false,
      password: 'pwd',
    });
    expect(api.documentPreview).not.toHaveBeenCalled();
    expect(result.objectUrl.value).toBe('blob:preview-1');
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

  it('非 Error 异常回落中文错误文案', async () => {
    const { result } = mountBlob({
      loadBlob: async () => {
        throw 'raw-failure';
      },
    });

    await settle();

    expect(result.error.value).toBe('文档内容加载失败');
    expect(result.loading.value).toBe(false);
  });

  it('enabled 为 false 时不请求接口，重新启用后自动加载', async () => {
    const enabled = ref(false);
    api.documentPreview.mockResolvedValue(new Blob(['doc']));
    const { result } = mountBlob({ api, documentId: '7', enabled });

    await settle();
    expect(api.documentPreview).not.toHaveBeenCalled();
    expect(result.loading.value).toBe(false);

    enabled.value = true;
    await settle();
    expect(api.documentPreview).toHaveBeenCalledWith('7');
    expect(result.objectUrl.value).toBe('blob:preview-1');
  });

  it('缺少文档标识时报错并复位 loading，旧请求结果被丢弃', async () => {
    const pending = deferred<Blob>();
    const documentId = ref<string | undefined>('1');
    api.documentPreview.mockReturnValue(pending.promise);
    const { result } = mountBlob({ api, documentId });

    await settle();
    expect(result.loading.value).toBe(true);

    documentId.value = undefined;
    await settle();
    expect(result.loading.value).toBe(false);
    expect(result.error.value).toBe('缺少文档标识，无法加载预览内容');
    expect(result.objectUrl.value).toBe('');

    pending.resolve(new Blob(['stale']));
    await settle();
    expect(result.objectUrl.value).toBe('');
    expect(result.loading.value).toBe(false);
  });

  it('重新加载时取消上一次 loadBlob 信号并忽略旧响应', async () => {
    const signals: Array<AbortSignal | undefined> = [];
    const first = deferred<Blob>();
    const second = deferred<Blob>();
    const loadBlob = vi.fn((signal?: AbortSignal) => {
      signals.push(signal);
      return signals.length === 1 ? first.promise : second.promise;
    });
    const { result } = mountBlob({ loadBlob });

    await settle();
    expect(signals).toHaveLength(1);
    expect(signals[0]?.aborted).toBe(false);

    const reload = result.load();
    await settle();
    expect(signals).toHaveLength(2);
    expect(signals[0]?.aborted).toBe(true);

    second.resolve(new Blob(['new']));
    await reload;
    await settle();
    expect(result.objectUrl.value).toBe('blob:preview-1');

    first.resolve(new Blob(['old']));
    await settle();
    expect(createObjectUrlSpy).toHaveBeenCalledTimes(1);
    expect(result.blob.value?.size).toBe(new Blob(['new']).size);
  });

  it('并发响应乱序到达时只采用最新请求并释放旧地址', async () => {
    const first = deferred<Blob>();
    const second = deferred<Blob>();
    api.documentPreview
      .mockReturnValueOnce(first.promise)
      .mockReturnValueOnce(second.promise);
    const { result } = mountBlob({ api, documentId: '1' });

    await settle();
    const reload = result.load();
    await settle();

    second.resolve(new Blob(['second']));
    await reload;
    await settle();
    expect(result.objectUrl.value).toBe('blob:preview-1');

    first.resolve(new Blob(['first']));
    await settle();
    expect(result.objectUrl.value).toBe('blob:preview-1');
    expect(createObjectUrlSpy).toHaveBeenCalledTimes(1);
    expect(revokeObjectUrlSpy).not.toHaveBeenCalled();
  });

  it('重试成功后释放旧对象地址并生成新地址', async () => {
    api.documentPreview
      .mockResolvedValueOnce(new Blob(['one']))
      .mockResolvedValueOnce(new Blob(['two']));
    createObjectUrlSpy
      .mockReturnValueOnce('blob:1')
      .mockReturnValueOnce('blob:2');
    const { result } = mountBlob({ api, documentId: '1' });

    await settle();
    expect(result.objectUrl.value).toBe('blob:1');

    await result.load();
    await settle();
    expect(revokeObjectUrlSpy).toHaveBeenCalledWith('blob:1');
    expect(result.objectUrl.value).toBe('blob:2');
  });

  it('卸载后中止在途 loadBlob 信号', async () => {
    const pending = deferred<Blob>();
    const signals: Array<AbortSignal | undefined> = [];
    const { unmount } = mountBlob({
      loadBlob: (signal) => {
        signals.push(signal);
        return pending.promise;
      },
    });

    await settle();
    expect(signals[0]?.aborted).toBe(false);

    unmount();
    expect(signals[0]?.aborted).toBe(true);
    pending.resolve(new Blob(['late']));
    await settle();
  });
});
