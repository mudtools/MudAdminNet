/* eslint-disable vue/one-component-per-file, vue/require-prop-types */
import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import CitationSourceViewer from '../citation-source-viewer.vue';

const blobFn = vi.hoisted(() => vi.fn());
// Office 样式表只关心组件是否加载，样式本身不参与断言
vi.mock('@vue-office/docx/lib/v3/index.css', () => ({}));
vi.mock('@vue-office/excel/lib/v3/index.css', () => ({}));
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

  it('不支持的格式给出提示且不渲染预览器', async () => {
    const wrapper = mountViewer({ fileName: 'archive.zip' });
    await flushPromises();

    expect(wrapper.find('.empty').exists()).toBe(true);
    expect(wrapper.text()).toContain('暂不支持在线预览');
  });

  it('加载失败时展示错误文案', async () => {
    blobFn.mockRejectedValue(new Error('网络异常'));
    const wrapper = mountViewer({ fileName: 'notes.txt' });
    await flushPromises();

    expect(wrapper.text()).toContain('网络异常');
    expect(wrapper.findAll('mark')).toHaveLength(0);
  });

  it('PDF 按引用页码跳转并支持翻页', async () => {
    blobFn.mockResolvedValue(new Blob(['pdf-bytes']));
    const wrapper = mountViewer({
      fileName: 'paper.pdf',
      focus: { endPosition: 10, page: 3, startPosition: 5 },
    });
    await flushPromises();
    expect(wrapper.find('.pdf-viewer').text()).toBe('3');

    const buttons = wrapper.findAll('button');
    const next = buttons.find((node) => node.text().includes('下一页'));
    await next?.trigger('click');
    expect(wrapper.find('.pdf-viewer').text()).toBe('4');
  });

  it('PDF 页码缺失/非法时回退到第 1 页', async () => {
    blobFn.mockResolvedValue(new Blob(['pdf-bytes']));
    const wrapper = mountViewer({
      fileName: 'paper.pdf',
      focus: { endPosition: 10, page: 0, startPosition: 5 },
    });
    await flushPromises();
    expect(wrapper.find('.pdf-viewer').text()).toBe('1');
  });

  it('docx/xlsx 动态加载 office 预览组件', async () => {
    blobFn.mockResolvedValue(new Blob(['docx']));
    const docx = mountViewer({ fileName: 'spec.docx' });
    await flushPromises();
    expect(docx.find('.docx-viewer').exists()).toBe(true);

    const xlsx = mountViewer({ fileName: 'spec.xlsx' });
    await flushPromises();
    expect(xlsx.find('.xlsx-viewer').exists()).toBe(true);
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
