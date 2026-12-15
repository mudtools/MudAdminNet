import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import SourceViewerModal from '../source-viewer-modal.vue';

const api = vi.hoisted(() => ({ aiKnowledgeDownload: vi.fn() }));
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('@/utils/download', () => ({
  downloadFileFromBlob: vi.fn(),
}));

const tKey = vi.hoisted(() => (key: string) => key);
vi.mock('@mud/ui/locales', () => ({ useI18n: () => ({ t: tKey }) }));

// pdfjs 在 jsdom 无法真实渲染，这里只关心父组件把 chunk.Page 换算成页码传入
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

vi.mock('@vue-office/docx', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'VueOfficeDocx',
      props: ['src'],
      setup: () => () => h('div', { class: 'docx-viewer' }),
    },
  };
});

vi.mock('@vue-office/excel', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'VueOfficeExcel',
      props: ['src'],
      setup: () => () => h('div', { class: 'xlsx-viewer' }),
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
    Alert: passthrough('Alert', ['message', 'type', 'showIcon']),
    Button: {
      name: 'Button',
      props: ['loading', 'size', 'disabled', 'type'],
      emits: ['click'],
      setup(_: any, { slots, emit }: any) {
        return () =>
          h('button', { onClick: () => emit('click') }, slots.default?.());
      },
    },
    Empty: {
      name: 'Empty',
      props: ['description'],
      setup(props: any) {
        return () => h('div', { class: 'empty' }, props.description);
      },
    },
    Spin: passthrough('Spin', ['spinning']),
    Tag: passthrough('Tag', ['color']),
    message: messageMock,
  };
});

const knowledgeId = 'k1';
const documentId = 100;

function mountViewer(props: Record<string, unknown> = {}) {
  return mount(SourceViewerModal, {
    props: {
      documentId,
      fileName: 'a.txt',
      knowledgeId,
      open: true,
      ...props,
    },
  });
}

/** 伪 Blob：组件在文本分支只消费 text() */
function textBlob(text: string) {
  return { text: async () => text } as unknown as Blob;
}

beforeEach(() => {
  vi.clearAllMocks();
  api.aiKnowledgeDownload.mockResolvedValue(textBlob('abcdEFGH'));
});

describe('原文视图', () => {
  it('使用系统标准弹窗承载，无默认底部操作栏且关闭时同步 open', async () => {
    const wrapper = mountViewer();
    await flushPromises();

    expect(modalState.options.width).toBe(960);
    expect(modalState.options.footer).toBe(false);
    expect(wrapper.find('.modal-title').text()).toBe(
      'pages.ai.knowledge.sourceViewTitle',
    );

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
    expect(api.aiKnowledgeDownload).toHaveBeenCalledWith(knowledgeId, 100);
    const marks = wrapper.findAll('mark');
    expect(marks).toHaveLength(1);
    expect(marks.at(0)?.text()).toBe('EFGH');
    expect(wrapper.text()).toContain('abcd');
    expect(wrapper.text()).toContain('GH');
  });

  it('无定位信息时整篇为普通文本', async () => {
    const wrapper = mountViewer({ fileName: 'notes.md' });
    await flushPromises();
    expect(wrapper.findAll('mark')).toHaveLength(0);
    expect(wrapper.text()).toContain('abcdEFGH');
  });

  it('不支持的格式给出提示且不需要下载', async () => {
    const wrapper = mountViewer({ fileName: 'archive.zip' });
    await flushPromises();
    expect(wrapper.find('.empty').exists()).toBe(true);
  });

  it('PDF 按 chunk.Page 跳转到目标页', async () => {
    api.aiKnowledgeDownload.mockResolvedValue(new Blob(['pdf-bytes']));
    const wrapper = mountViewer({
      fileName: 'paper.pdf',
      focus: { endPosition: 10, page: 3, startPosition: 5 },
    });
    await flushPromises();
    expect(wrapper.find('.pdf-viewer').text()).toBe('3');
    // 翻页控件应在总页数未知时仍可前进
    const buttons = wrapper.findAll('button');
    const next = buttons.find((node) => node.text().includes('NextPage'));
    await next?.trigger('click');
    expect(wrapper.find('.pdf-viewer').text()).toBe('4');
  });

  it('PDF 页码缺失/非法时回退到第 1 页', async () => {
    api.aiKnowledgeDownload.mockResolvedValue(new Blob(['pdf-bytes']));
    const wrapper = mountViewer({
      fileName: 'paper.pdf',
      focus: { endPosition: 10, page: 0, startPosition: 5 },
    });
    await flushPromises();
    expect(wrapper.find('.pdf-viewer').text()).toBe('1');
  });

  it('docx/xlsx 走 office 预览渲染器', async () => {
    api.aiKnowledgeDownload.mockResolvedValue(new Blob(['docx']));
    const docx = mountViewer({ fileName: 'spec.docx' });
    await flushPromises();
    expect(docx.find('.docx-viewer').exists()).toBe(true);

    const xlsx = mountViewer({ fileName: 'spec.xlsx' });
    await flushPromises();
    expect(xlsx.find('.xlsx-viewer').exists()).toBe(true);
  });

  it('点击「下载原文」复用既有下载工具', async () => {
    const { downloadFileFromBlob } = await import('@/utils/download');
    api.aiKnowledgeDownload.mockResolvedValue(new Blob(['bytes']));
    const wrapper = mountViewer({ fileName: 'notes.txt' });
    await flushPromises();
    const button = wrapper
      .findAll('button')
      .find((node) => node.text().includes('sourceViewDownload'));
    await button?.trigger('click');
    await flushPromises();
    expect(downloadFileFromBlob).toHaveBeenCalledWith({
      fileName: 'notes.txt',
      source: expect.any(Blob),
    });
  });
});
