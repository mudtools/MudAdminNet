/* eslint-disable vue/one-component-per-file -- 测试内定义宿主与渲染器替身组件。 */
import type { AlovaInstanceType } from '@mud/contracts/http';

import type { DocumentApi } from '../../api/index.js';

import { createApp, h, nextTick, reactive, ref } from 'vue';

import { DEFAULT_PREVIEW_MAX_BYTES } from '@mud/foundation/document';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { createDocumentApi } from '../../api/index.js';
import DocumentPreviewContent from '../DocumentPreviewContent.vue';

const rendererState = vi.hoisted(() => ({
  mountCount: 0,
  shouldEmitError: false,
}));

vi.mock('../renderers/text.vue', async () => {
  const { defineComponent, h, onMounted } = await import('vue');
  return {
    __esModule: true,
    default: defineComponent({
      name: 'StubDocumentTextRenderer',
      props: {
        fileName: { default: '', type: String },
        src: { required: true, type: String },
      },
      emits: ['error'],
      setup(props, { emit }) {
        rendererState.mountCount += 1;
        onMounted(() => {
          if (rendererState.shouldEmitError) {
            emit('error', '渲染失败');
          }
        });
        return () =>
          h(
            'div',
            {
              'data-file': props.fileName,
              'data-stub': 'text',
            },
            props.src,
          );
      },
    }),
  };
});

vi.mock('../renderers/image.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    __esModule: true,
    default: defineComponent({
      name: 'StubDocumentImageRenderer',
      props: {
        fileName: { default: '', type: String },
        src: { required: true, type: String },
      },
      setup(props) {
        return () =>
          h('img', {
            'data-stub': 'image',
            alt: props.fileName,
            src: props.src,
          });
      },
    }),
  };
});

const http = {
  delete: vi.fn(),
  get: vi.fn(),
  post: vi.fn(),
  put: vi.fn(),
};
const api = createDocumentApi(http as unknown as AlovaInstanceType);

let unmountFns: (() => void)[] = [];

interface PreviewState {
  api: DocumentApi;
  documentId: string;
  fileName: string;
  fileSize?: null | number | string;
  fileSuffix?: string;
  recycled?: boolean;
}

function mountPreview(overrides: Partial<PreviewState> = {}) {
  const state = reactive<PreviewState>({
    api,
    documentId: '1',
    fileName: 'a.txt',
    ...overrides,
  });
  const contentRef = ref<InstanceType<typeof DocumentPreviewContent>>();
  const errors: string[] = [];
  const app = createApp({
    setup() {
      return () =>
        h(DocumentPreviewContent, {
          api: state.api,
          documentId: state.documentId,
          fileName: state.fileName,
          fileSize: state.fileSize,
          fileSuffix: state.fileSuffix,
          recycled: state.recycled,
          ref: contentRef,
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
  return { container, contentRef, errors, state, unmount };
}

async function flush() {
  for (let index = 0; index < 8; index += 1) {
    await new Promise((resolve) => setTimeout(resolve, 0));
    await Promise.resolve();
    await nextTick();
  }
}

beforeEach(() => {
  vi.resetAllMocks();
  rendererState.mountCount = 0;
  rendererState.shouldEmitError = false;
  unmountFns = [];
  http.get.mockResolvedValue(new Blob(['content']));
  vi.stubGlobal('URL', {
    ...URL,
    createObjectURL: vi.fn(() => 'blob:preview-1'),
    revokeObjectURL: vi.fn(),
  });
});

afterEach(() => {
  for (const unmount of unmountFns) {
    unmount();
  }
  vi.unstubAllGlobals();
});

describe('DocumentPreviewContent 状态机', () => {
  it('不支持的后缀不请求接口并暴露 unsupported 状态', async () => {
    const { container, contentRef } = mountPreview({ fileName: 'a.bin' });
    await flush();

    expect(contentRef.value?.status).toBe('unsupported');
    expect(contentRef.value?.statusMessage).toBe(
      '暂不支持在线预览，请下载后查看。',
    );
    expect(http.get).not.toHaveBeenCalled();
    expect(container.querySelector('[data-stub]')).toBeNull();
  });

  it('超过体积阈值时不请求接口并暴露 too-large 状态', async () => {
    const { contentRef } = mountPreview({
      fileSize: DEFAULT_PREVIEW_MAX_BYTES + 1,
      fileName: 'a.txt',
    });
    await flush();

    expect(contentRef.value?.status).toBe('too-large');
    expect(contentRef.value?.statusMessage).toContain('50 MiB');
    expect(http.get).not.toHaveBeenCalled();
  });

  it('文本文件加载成功后渲染渲染器，fileName 缺省也不报错', async () => {
    const { container, contentRef } = mountPreview({
      fileName: '',
      fileSuffix: 'txt',
    });
    await flush();

    expect(contentRef.value?.status).toBe('ready');
    expect(http.get).toHaveBeenCalledWith(
      '/document/1/preview',
      expect.objectContaining({
        isTransformResponse: false,
        responseType: 'blob',
      }),
    );
    const stub = container.querySelector('[data-stub="text"]');
    expect(stub).not.toBeNull();
    expect(stub?.textContent).toBe('blob:preview-1');
    expect(stub?.getAttribute('data-file')).toBe('');
  });

  it('图片文件按原图地址渲染', async () => {
    const { container, contentRef } = mountPreview({
      fileName: 'a.png',
    });
    await flush();

    expect(contentRef.value?.status).toBe('ready');
    expect(
      container.querySelector('[data-stub="image"]')?.getAttribute('src'),
    ).toBe('blob:preview-1');
  });

  it('渲染器报错后进入 error 并卸载失败渲染器，重试成功后恢复 ready', async () => {
    rendererState.shouldEmitError = true;
    const { container, contentRef, errors } = mountPreview({
      fileName: 'a.txt',
    });
    await flush();

    expect(contentRef.value?.status).toBe('error');
    expect(contentRef.value?.statusMessage).toBe('渲染失败');
    expect(errors).toEqual(['渲染失败']);
    expect(container.querySelector('[data-stub]')).toBeNull();
    expect(rendererState.mountCount).toBe(1);

    rendererState.shouldEmitError = false;
    await contentRef.value?.load();
    await flush();

    expect(http.get).toHaveBeenCalledTimes(2);
    expect(contentRef.value?.status).toBe('ready');
    expect(container.querySelector('[data-stub]')).not.toBeNull();
    expect(rendererState.mountCount).toBe(2);
  });
});
