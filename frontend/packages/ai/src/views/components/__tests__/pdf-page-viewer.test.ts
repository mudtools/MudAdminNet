import { flushPromises, mount } from '@vue/test-utils';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import PdfPageViewer from '../pdf-page-viewer.vue';

const pdfjsMock = vi.hoisted(() => ({
  GlobalWorkerOptions: { workerSrc: '' },
  getDocument: vi.fn(),
}));

vi.mock('pdfjs-dist', () => pdfjsMock);
vi.mock('pdfjs-dist/build/pdf.worker.min.mjs?url', () => ({
  default: '/fake-pdf.worker.mjs',
}));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Spin: {
      name: 'Spin',
      props: ['spinning'],
      setup(_: any, { slots }: any) {
        return () => h('div', slots.default?.());
      },
    },
  };
});

function createFakePdf(srcUrl: string) {
  const renderSpy = vi.fn(() => ({ promise: Promise.resolve() }));
  const getPage = vi.fn(async (pageNumber: number) => ({
    getViewport: ({ scale }: { scale: number }) => ({
      height: 800 * scale,
      scale,
      width: 600 * scale,
    }),
    render: renderSpy,
    pageNumber,
  }));
  const pdf = {
    getPage,
    numPages: 5,
    renderSpy,
  };
  return {
    loadingTask: { destroy: vi.fn(), promise: Promise.resolve(pdf) },
    pdf,
    srcUrl,
  };
}

let instances: ReturnType<typeof createFakePdf>[] = [];

beforeEach(() => {
  vi.clearAllMocks();
  vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(
    {} as CanvasRenderingContext2D,
  );
  instances = [];
  pdfjsMock.getDocument.mockImplementation(({ url }: { url: string }) => {
    const instance = createFakePdf(url);
    instances.push(instance);
    return instance.loadingTask;
  });
});

afterEach(() => {
  vi.restoreAllMocks();
});

describe('PDF 单页定位查看器', () => {
  it('挂载后立即渲染目标页画布并上报总页数（首帧 canvasRef 就绪后触发）', async () => {
    const wrapper = mount(PdfPageViewer, {
      props: {
        focusPoint: { left: 40, top: 120 },
        pageNumber: 2,
        src: 'blob:a',
      },
    });
    await flushPromises();

    expect(instances).toHaveLength(1);
    expect(instances[0]?.pdf.getPage).toHaveBeenCalledWith(2);
    expect(instances[0]?.pdf.renderSpy).toHaveBeenCalledTimes(1);
    const canvas = wrapper.find('canvas').element as HTMLCanvasElement;
    expect(canvas.width).toBeGreaterThan(0);
    expect(canvas.height).toBeGreaterThan(0);
    expect(wrapper.emitted('ready')).toEqual([[5]]);
  });

  it('同文档翻页复用已加载文档，切换 src 释放旧文档并加载新文档', async () => {
    const wrapper = mount(PdfPageViewer, {
      props: { pageNumber: 1, src: 'blob:a' },
    });
    await flushPromises();
    expect(instances).toHaveLength(1);

    await wrapper.setProps({ pageNumber: 3 });
    await flushPromises();
    expect(instances).toHaveLength(1);
    expect(instances[0]?.pdf.getPage).toHaveBeenLastCalledWith(3);

    await wrapper.setProps({ pageNumber: 1, src: 'blob:b' });
    await flushPromises();
    expect(instances[0]?.loadingTask.destroy).toHaveBeenCalled();
    expect(instances).toHaveLength(2);
    expect(instances[1]?.pdf.getPage).toHaveBeenCalledWith(1);
  });

  it('画布上下文不可用时发出 failed', async () => {
    const getContext = vi
      .spyOn(HTMLCanvasElement.prototype, 'getContext')
      .mockReturnValueOnce(null);
    const wrapper = mount(PdfPageViewer, {
      props: { pageNumber: 1, src: 'blob:ctx' },
    });
    await flushPromises();

    expect(wrapper.emitted('failed')).toEqual([[]]);
    getContext.mockRestore();
  });
});
