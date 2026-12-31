import { createApp, h, nextTick, reactive } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import PptxRenderer from '../pptx.vue';

const openMock = vi.hoisted(() => vi.fn());
const fetchMock = vi.fn();

vi.mock('@file-viewer/pptx', () => ({
  PptxViewer: { open: openMock },
}));
vi.mock('@file-viewer/pptx/styles.css', () => ({}));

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

function mountPptx(initial: { fileName?: string; src: string }) {
  const state = reactive({ ...initial });
  const errors: string[] = [];
  const app = createApp({
    setup() {
      return () =>
        h(PptxRenderer, {
          fileName: state.fileName,
          src: state.src,
          onError: (message: string) => errors.push(message),
        });
    },
  });
  const container = document.createElement('div');
  document.body.appendChild(container);
  app.mount(container);
  const unmount = () => {
    app.unmount();
    container.remove();
  };
  unmountFns.push(unmount);
  return { container, errors, state, unmount };
}

function pptxResponse(ok = true) {
  return {
    ok,
    arrayBuffer: async () => new ArrayBuffer(8),
  } as Response;
}

async function flush() {
  for (let index = 0; index < 8; index += 1) {
    await Promise.resolve();
    await nextTick();
  }
}

beforeEach(() => {
  vi.resetAllMocks();
  unmountFns = [];
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockResolvedValue(pptxResponse());
});

afterEach(() => {
  for (const unmount of unmountFns) {
    unmount();
  }
  vi.unstubAllGlobals();
});

describe('DocumentPptxRenderer', () => {
  it('fetch 失败时展示中文错误并触发 error 事件', async () => {
    fetchMock.mockResolvedValue(pptxResponse(false));
    const { container, errors } = mountPptx({ src: 'blob:bad' });

    await flush();

    expect(container.textContent).toContain('PPTX 内容读取失败');
    expect(errors).toEqual(['PPTX 内容读取失败']);
  });

  it('并发切换 src 时旧实例被销毁且不覆盖新实例，卸载时销毁新实例', async () => {
    const first = deferred<{ destroy: ReturnType<typeof vi.fn> }>();
    const second = deferred<{ destroy: ReturnType<typeof vi.fn> }>();
    openMock
      .mockReturnValueOnce(first.promise)
      .mockReturnValueOnce(second.promise);
    const { state, unmount } = mountPptx({ src: 'blob:first' });

    await flush();
    expect(openMock).toHaveBeenCalledTimes(1);

    state.src = 'blob:second';
    await flush();
    expect(openMock).toHaveBeenCalledTimes(2);

    const secondInstance = { destroy: vi.fn() };
    second.resolve(secondInstance);
    await flush();
    expect(secondInstance.destroy).not.toHaveBeenCalled();

    const firstInstance = { destroy: vi.fn() };
    first.resolve(firstInstance);
    await flush();
    expect(firstInstance.destroy).toHaveBeenCalledTimes(1);
    expect(secondInstance.destroy).not.toHaveBeenCalled();

    unmount();
    expect(secondInstance.destroy).toHaveBeenCalledTimes(1);
  });

  it('src 清空时复位 loading 并中止在途 fetch', async () => {
    let signal: AbortSignal | undefined;
    fetchMock.mockImplementation((_url: string, init?: RequestInit) => {
      signal = init?.signal ?? undefined;
      return new Promise<Response>(() => {});
    });
    const { container, state } = mountPptx({ src: 'blob:slow' });

    await flush();
    expect(container.textContent).toContain('正在解析演示文稿');
    expect(signal?.aborted).toBe(false);

    state.src = '';
    await flush();
    expect(signal?.aborted).toBe(true);
    expect(container.textContent).not.toContain('正在解析演示文稿');
  });
});
