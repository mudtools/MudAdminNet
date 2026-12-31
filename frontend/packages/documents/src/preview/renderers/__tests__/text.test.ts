import { createApp, h, nextTick, reactive } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import TextRenderer from '../text.vue';

const fetchMock = vi.fn();

let unmountFns: (() => void)[] = [];

interface TextState {
  fileName?: string;
  src: string;
}

function mountText(initial: TextState) {
  const state = reactive<TextState>({ ...initial });
  const app = createApp({
    setup() {
      return () =>
        h(TextRenderer, {
          fileName: state.fileName,
          src: state.src,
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
  return { container, state, unmount };
}

function response(content: string, ok = true) {
  return { ok, text: async () => content } as Response;
}

async function flush() {
  for (let index = 0; index < 6; index += 1) {
    await Promise.resolve();
    await nextTick();
  }
}

beforeEach(() => {
  vi.resetAllMocks();
  unmountFns = [];
  vi.stubGlobal('fetch', fetchMock);
});

afterEach(() => {
  for (const unmount of unmountFns) {
    unmount();
  }
  vi.unstubAllGlobals();
});

describe('DocumentTextRenderer', () => {
  it('fileName 缺省时按纯文本展示，不因 toLowerCase 抛错', async () => {
    fetchMock.mockResolvedValue(response('hello'));
    const { container } = mountText({ src: 'blob:text' });

    await flush();

    expect(fetchMock).toHaveBeenCalledWith(
      'blob:text',
      expect.objectContaining({ signal: expect.any(AbortSignal) }),
    );
    expect(container.querySelector('pre')?.textContent).toBe('hello');
    expect(container.textContent).not.toContain('文本内容读取失败');
  });

  it('fileName 变为 .json 后重新拉取并格式化', async () => {
    fetchMock.mockResolvedValue(response('{"a":1}'));
    const { container, state } = mountText({
      fileName: 'a.txt',
      src: 'blob:text',
    });
    await flush();
    expect(container.querySelector('pre')?.textContent).toBe('{"a":1}');

    state.fileName = 'a.json';
    await flush();
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(container.querySelector('pre')?.textContent).toBe('{\n  "a": 1\n}');
  });

  it('响应非成功状态时显示中文错误提示', async () => {
    fetchMock.mockResolvedValue(response('', false));
    const { container } = mountText({ fileName: 'a.txt', src: 'blob:bad' });

    await flush();

    expect(container.textContent).toContain('文本内容读取失败');
    expect(container.querySelector('pre')).toBeNull();
  });

  it('src 清空时复位 loading 并中止在途请求', async () => {
    let signal: AbortSignal | undefined;
    fetchMock.mockImplementation((_url: string, init?: RequestInit) => {
      signal = init?.signal ?? undefined;
      return new Promise<Response>(() => {});
    });
    const { container, state } = mountText({
      fileName: 'a.txt',
      src: 'blob:slow',
    });

    await flush();
    expect(container.textContent).toContain('正在加载文本内容');

    state.src = '';
    await flush();
    expect(signal?.aborted).toBe(true);
    expect(container.textContent).not.toContain('正在加载文本内容');
  });
});
