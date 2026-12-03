import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import OfficePreview from '../index.vue';

const api = vi.hoisted(() => ({
  documentDownload: vi.fn(),
  documentPreview: vi.fn(),
  documentPublicShareContent: vi.fn(),
}));

vi.mock('@/api/document', () => api);
vi.mock('@/utils/download', () => ({ downloadFileFromBlob: vi.fn() }));
vi.mock('../renderers/docx.vue', () => ({
  __esModule: true,
  default: {
    name: 'DocxRenderer',
    props: ['src'],
    template: '<div class="docx-renderer">{{ src }}</div>',
  },
}));
vi.mock('../renderers/excel.vue', () => ({
  __esModule: true,
  default: {
    name: 'ExcelRenderer',
    props: ['src'],
    template: '<div class="excel-renderer">{{ src }}</div>',
  },
}));
vi.mock('../renderers/pdf.vue', () => ({
  __esModule: true,
  default: {
    name: 'PdfRenderer',
    props: ['src'],
    template: '<div class="pdf-renderer">{{ src }}</div>',
  },
}));
vi.mock('../renderers/pptx.vue', () => ({
  __esModule: true,
  default: {
    name: 'PptxRenderer',
    props: ['src'],
    template: '<div class="pptx-renderer">{{ src }}</div>',
  },
}));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Alert: {
      props: ['message'],
      setup: (props: { message: string }) => () => h('div', props.message),
    },
    Button: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('button', slots.default?.()),
    },
    Spin: {
      props: ['classes', 'spinning'],
      setup:
        (props: { classes?: Record<string, string> }, { attrs, slots }: any) =>
        () =>
          h('div', attrs, [
            h(
              'div',
              { class: ['ant-spin-container', props.classes?.container] },
              slots.default?.(),
            ),
          ]),
    },
  };
});

const createObjectURL = vi.fn(() => 'blob:document-preview');
const revokeObjectURL = vi.fn();

beforeEach(() => {
  vi.clearAllMocks();
  Object.defineProperty(URL, 'createObjectURL', {
    configurable: true,
    value: createObjectURL,
  });
  Object.defineProperty(URL, 'revokeObjectURL', {
    configurable: true,
    value: revokeObjectURL,
  });
  api.documentPreview.mockResolvedValue(
    new Blob(['document'], { type: 'application/octet-stream' }),
  );
});

describe('OfficePreview 分发与 Blob 生命周期', () => {
  it.each([
    ['docx', 'DocxRenderer', '.docx-renderer'],
    ['xlsx', 'ExcelRenderer', '.excel-renderer'],
    ['pdf', 'PdfRenderer', '.pdf-renderer'],
    ['pptx', 'PptxRenderer', '.pptx-renderer'],
  ])(
    '按 %s 扩展名动态加载渲染器并释放 Object URL',
    async (suffix, name, selector) => {
      const wrapper = mount(OfficePreview, {
        props: {
          documentId: '9007199254740993',
          fileName: `示例.${suffix}`,
          fileSuffix: suffix,
          fileSize: '1024',
        },
      });

      await flushPromises();
      await flushPromises();

      expect(api.documentPreview).toHaveBeenCalledWith('9007199254740993');
      expect(createObjectURL).toHaveBeenCalledWith(expect.any(Blob));
      expect(wrapper.findComponent({ name }).props('src')).toBe(
        'blob:document-preview',
      );
      expect(wrapper.find(selector).exists()).toBe(true);

      wrapper.unmount();
      expect(revokeObjectURL).toHaveBeenCalledWith('blob:document-preview');
    },
  );

  it('.xls 不请求预览端点并提示转换或下载', async () => {
    const wrapper = mount(OfficePreview, {
      props: {
        documentId: '1',
        fileName: '旧表.xls',
        fileSuffix: 'xls',
        fileSize: '1024',
      },
    });
    await flushPromises();

    expect(api.documentPreview).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('暂不支持在线预览 .xls');
    // 标题栏（文件名/类型/下载）由预览弹窗承载，组件内只保留内容区
    expect(wrapper.find('button').exists()).toBe(false);
  });

  it('匿名分享预览通过 POST 获取 Blob', async () => {
    api.documentPublicShareContent.mockResolvedValue(
      new Blob(['share'], { type: 'application/pdf' }),
    );
    const wrapper = mount(OfficePreview, {
      props: {
        fileName: '分享.pdf',
        fileSuffix: 'pdf',
        fileSize: '1024',
        password: '123456',
        shareCode: 'public-code',
      },
    });
    await flushPromises();
    await flushPromises();

    expect(api.documentPublicShareContent).toHaveBeenCalledWith({
      code: 'public-code',
      download: false,
      password: '123456',
    });
    expect(wrapper.find('.pdf-renderer').exists()).toBe(true);
  });

  it('内容区参与高度分配，全屏弹窗内可撑满剩余高度', async () => {
    const wrapper = mount(OfficePreview, {
      props: {
        documentId: '1',
        fileName: '示例.pdf',
        fileSuffix: 'pdf',
        fileSize: '1024',
      },
    });
    await flushPromises();
    await flushPromises();

    expect(wrapper.classes()).toEqual(
      expect.arrayContaining(['flex', 'h-full', 'min-h-0', 'flex-col']),
    );

    const spin = wrapper.find('.ant-spin-container');
    expect(spin.exists()).toBe(true);
    expect(spin.classes()).toEqual(
      expect.arrayContaining(['h-full', 'min-h-0']),
    );
    expect(spin.element.parentElement?.className).toContain('flex-1');
  });
});
