import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import CitationSourceViewer from '../citation-source-viewer.vue';

const blobFn = vi.hoisted(() => vi.fn());

vi.mock('@mud/ui/business/document-preview', async () => {
  const { h } = await import('vue');
  return {
    DocumentPreview: {
      name: 'DocumentPreviewStub',
      props: ['documentId', 'fileName', 'loadBlob'],
      setup(props: any) {
        return () =>
          h('div', {
            class: 'document-preview-stub',
            'data-doc-id': props.documentId,
            'data-file-name': props.fileName,
          });
      },
    },
  };
});

vi.mock('../pdf-page-viewer.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'PdfPageViewer',
      props: ['pageNumber', 'src'],
      setup(props: any) {
        return () =>
          h('div', { class: 'pdf-viewer' }, String(props.pageNumber));
      },
    },
  };
});

const messageMock = vi.hoisted(() => ({ error: vi.fn(), success: vi.fn() }));
const modalState = vi.hoisted(() => ({
  api: null as any,
  options: null as any,
}));

vi.mock('@mud/ui/popup', async () => {
  const { h, ref } = await import('vue');
  return {
    useVbenModal: (options: any) => {
      modalState.options = options;
      const isOpen = ref(false);
      const api = {
        close: () => {
          isOpen.value = false;
          options.onOpenChange?.(false);
        },
        open: () => {
          isOpen.value = true;
          options.onOpenChange?.(true);
        },
      };
      modalState.api = api;
      const BasicModal = {
        name: 'BasicModal',
        props: ['title', 'width'],
        setup(props: any, { slots }: any) {
          return () =>
            isOpen.value
              ? h('section', { class: 'modal' }, [
                  h('header', { class: 'modal-title' }, props.title),
                  slots.default?.(),
                ])
              : null;
        },
      };
      return [BasicModal, api];
    },
  };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: any, { slots }: any) {
      return () => slots.default?.();
    },
  });
  return {
    Alert: {
      name: 'Alert',
      props: ['message', 'type', 'showIcon'],
      setup(props: any) {
        return () => h('div', { class: 'alert-stub' }, props.message);
      },
    },
    Button: {
      name: 'Button',
      props: ['loading', 'size', 'disabled', 'type'],
      emits: ['click'],
      setup(_: any, { slots, emit }: any) {
        return () =>
          h('button', { onClick: () => emit('click') }, slots.default?.());
      },
    },
    Spin: passthrough('Spin', ['spinning']),
    Tag: passthrough('Tag', ['color']),
    message: messageMock,
  };
});

/** 伪 Blob：文本分支只消费 text() */
function textBlob(text: string) {
  return { text: async () => text } as unknown as Blob;
}

function mountViewer(props: Record<string, unknown> = {}) {
  return mount(CitationSourceViewer, {
    props: {
      fileName: 'a.txt',
      loadBlob: blobFn,
      open: true,
      ...props,
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  blobFn.mockResolvedValue(textBlob('abcdEFGH'));
});

describe('引用原文查看器', () => {
  it('打开即读取字节并渲染标题；关闭时同步 update:open', async () => {
    const wrapper = mountViewer({ fileName: 'notes.txt' });
    await flushPromises();

    expect(blobFn).toHaveBeenCalledTimes(1);
    expect(modalState.options.width).toBe(960);
    expect(wrapper.find('.modal-title').text()).toBe('查看原文 · notes.txt');

    modalState.api.close();
    await flushPromises();
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });

  it('文本类按 [startPosition, endPosition) 高亮命中区间', async () => {
    const wrapper = mountViewer({
      fileName: 'notes.txt',
      focus: { endPosition: 8, page: null, startPosition: 4 },
    });
    await flushPromises();

    const marks = wrapper.findAll('mark');
    expect(marks).toHaveLength(1);
    expect(marks.at(0)?.text()).toBe('EFGH');
    expect(wrapper.text()).toContain('abcd');
  });

  it('无定位信息时整篇为普通文本', async () => {
    const wrapper = mountViewer({ fileName: 'notes.md' });
    await flushPromises();

    expect(wrapper.findAll('mark')).toHaveLength(0);
    expect(wrapper.text()).toContain('abcdEFGH');
  });

  it('同一文档切换定位只重算高亮，不重复读取字节', async () => {
    const wrapper = mountViewer({
      fileName: 'notes.txt',
      focus: { endPosition: 8, page: null, startPosition: 4 },
    });
    await flushPromises();
    expect(wrapper.findAll('mark').at(0)?.text()).toBe('EFGH');

    await wrapper.setProps({
      focus: { endPosition: 4, page: null, startPosition: 0 },
    });
    await flushPromises();

    expect(blobFn).toHaveBeenCalledTimes(1);
    expect(wrapper.findAll('mark').at(0)?.text()).toBe('abcd');
  });

  it('不支持的格式交给系统预览组件统一展示提示', async () => {
    const wrapper = mountViewer({ fileName: 'archive.zip' });
    await flushPromises();

    const preview = wrapper.find('.document-preview-stub');
    expect(preview.exists()).toBe(true);
    expect(preview.attributes('data-file-name')).toBe('archive.zip');
  });

  it('文本加载失败时展示错误文案', async () => {
    blobFn.mockRejectedValue(new Error('网络异常'));
    const wrapper = mountViewer({ fileName: 'notes.txt' });
    await flushPromises();

    expect(wrapper.text()).toContain('网络异常');
    expect(wrapper.findAll('mark')).toHaveLength(0);
  });

  it('PDF 引用定位跳到目标页并支持翻页', async () => {
    blobFn.mockResolvedValue(new Blob(['pdf-bytes']));
    const wrapper = mountViewer({
      fileName: 'paper.pdf',
      focus: { endPosition: 10, page: 3, startPosition: 5 },
    });
    await flushPromises();
    expect(wrapper.find('.pdf-viewer').text()).toBe('3');
    expect(wrapper.find('.document-preview-stub').exists()).toBe(false);

    const buttons = wrapper.findAll('button');
    const next = buttons.find((node) => node.text().includes('下一页'));
    await next?.trigger('click');
    expect(wrapper.find('.pdf-viewer').text()).toBe('4');
  });

  it('PDF 定位页码非法时回退到第 1 页', async () => {
    blobFn.mockResolvedValue(new Blob(['pdf-bytes']));
    const wrapper = mountViewer({
      fileName: 'paper.pdf',
      focus: { endPosition: 10, page: 0, startPosition: 5 },
    });
    await flushPromises();
    expect(wrapper.find('.pdf-viewer').text()).toBe('1');
  });

  it('普通 PDF 与 Office 文件复用系统 DocumentPreview，并透传注入的原文读取函数', async () => {
    blobFn.mockResolvedValue(new Blob(['binary-bytes']));
    const pdf = mountViewer({ fileName: 'paper.pdf' });
    await flushPromises();
    expect(pdf.find('.document-preview-stub').exists()).toBe(true);
    expect(pdf.find('.pdf-viewer').exists()).toBe(false);
    expect(blobFn).not.toHaveBeenCalled();

    const pdfLoader = pdf
      .findComponent({ name: 'DocumentPreviewStub' })
      .props('loadBlob') as () => Promise<Blob>;
    await expect(pdfLoader()).resolves.toBeInstanceOf(Blob);
    expect(blobFn).toHaveBeenCalledTimes(1);

    for (const fileName of ['spec.docx', 'spec.xlsx', 'deck.pptx']) {
      const wrapper = mountViewer({ fileName });
      await flushPromises();
      const stub = wrapper.findComponent({ name: 'DocumentPreviewStub' });
      expect(stub.exists()).toBe(true);
      expect(stub.props('fileName')).toBe(fileName);
    }
  });

  it('PDF 从定位视图切回普通浏览时改用系统预览组件并重新挂载', async () => {
    blobFn.mockResolvedValue(new Blob(['pdf-bytes']));
    const wrapper = mountViewer({
      fileName: 'paper.pdf',
      focus: { page: 2, startPosition: 0, endPosition: 4 },
    });
    await flushPromises();
    expect(wrapper.find('.pdf-viewer').exists()).toBe(true);

    await wrapper.setProps({ focus: null });
    await flushPromises();
    expect(wrapper.find('.pdf-viewer').exists()).toBe(false);
    expect(wrapper.find('.document-preview-stub').exists()).toBe(true);
  });

  it('点击下载复用注入的下载实现', async () => {
    const download = vi.fn(async () => {});
    const wrapper = mountViewer({ download });
    await flushPromises();

    const button = wrapper.findAll('button').find((node) => {
      return node.text().includes('下载');
    });
    await button?.trigger('click');
    await flushPromises();
    expect(download).toHaveBeenCalledTimes(1);
  });
});
