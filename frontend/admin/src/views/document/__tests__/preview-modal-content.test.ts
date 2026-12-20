import { mount } from '@vue/test-utils';
import { h, nextTick } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentPreviewModal from '../list/document-preview-modal.vue';
import SharePreviewModal from '../public-share/share-preview-modal.vue';

const modals = vi.hoisted(() => ({
  options: [] as Record<string, any>[],
  payload: {} as Record<string, any>,
}));

vi.mock('@/components', () => ({
  useVbenModal: (options: Record<string, any>) => {
    modals.options.push(options);
    return [
      {
        name: 'BasicModal',
        props: ['title'],
        setup:
          (_: unknown, { slots }: any) =>
          () =>
            h('div', [
              h('div', { class: 'modal-header' }, [
                slots.title?.(),
                slots['header-extra']?.(),
              ]),
              h('div', { class: 'modal-body' }, [slots.default?.()]),
            ]),
      },
      { close: vi.fn(), getData: () => modals.payload },
    ];
  },
}));

vi.mock('@/components/office-preview/index.vue', () => ({
  default: {
    name: 'OfficePreview',
    props: ['documentId', 'fileName', 'fileSize', 'fileSuffix'],
    template: '<div class="office-preview" />',
  },
}));

const document = {
  fileSize: 5011,
  fileSuffix: 'xlsx',
  id: '1',
  name: '用户数据',
};

const cases = [
  ['文档列表', DocumentPreviewModal, '文档预览', { document }],
  [
    '回收站',
    DocumentPreviewModal,
    '回收站文档预览',
    {
      document,
      recycled: true,
      titleKey: 'pages.document.recycle.previewTitle',
    },
  ],
  [
    '公开分享',
    SharePreviewModal,
    '分享文档预览',
    {
      code: 'share-code',
      password: '123456',
      share: { fileName: '用户数据.xlsx', fileSize: 5011, fileSuffix: 'xlsx' },
    },
  ],
] as const;

describe('文档预览弹窗标题栏', () => {
  beforeEach(() => {
    modals.options.length = 0;
    modals.payload = {};
  });

  it.each(cases)(
    '%s把文件名、类型体积与下载按钮收进标题栏',
    async (_name, component, label, payload) => {
      modals.payload = payload;
      const wrapper = mount(component as any);

      const options = modals.options.at(-1);
      expect(options?.contentClass).toBe('document-preview-content');

      options?.onOpenChange?.(true);
      await nextTick();

      const header = wrapper.find('.modal-header');
      expect(header.text()).toContain(label);
      expect(header.text()).toContain('用户数据.xlsx');
      expect(header.text()).toContain('xlsx · 4.9 KB');
      const downloadButton = header.find('button[aria-label="下载"]');
      expect(downloadButton.exists()).toBe(true);
      expect(downloadButton.find('svg').exists()).toBe(true);
      // 标题栏只留图标，不再有“下载”文字
      expect(header.text()).not.toContain('下载');

      // 正文只保留文档渲染器，不再重复标题/类型/下载
      const body = wrapper.find('.modal-body');
      expect(body.text()).not.toContain('下载');
      expect(
        wrapper.findComponent({ name: 'OfficePreview' }).props('fileName'),
      ).toBe('用户数据.xlsx');

      wrapper.unmount();
    },
  );
});

describe('预览弹窗下载权限位', () => {
  beforeEach(() => {
    modals.options.length = 0;
    modals.payload = {};
  });

  it('canDownload 为 false 时不渲染标题栏下载按钮', async () => {
    modals.payload = { canDownload: false, document };
    const wrapper = mount(DocumentPreviewModal);

    const options = modals.options.at(-1);
    options?.onOpenChange?.(true);
    await nextTick();

    expect(wrapper.find('.modal-header').text()).toContain('用户数据.xlsx');
    expect(wrapper.find('button[aria-label="下载"]').exists()).toBe(false);
    wrapper.unmount();
  });

  it('canDownload 缺省或为 true 时保留下载入口', async () => {
    modals.payload = { document };
    const wrapper = mount(DocumentPreviewModal);

    const options = modals.options.at(-1);
    options?.onOpenChange?.(true);
    await nextTick();

    expect(wrapper.find('button[aria-label="下载"]').exists()).toBe(true);
    wrapper.unmount();
  });
});
