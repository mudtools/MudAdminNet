import { mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentPreviewModal from '../list/document-preview-modal.vue';
import SharePreviewModal from '../public-share/share-preview-modal.vue';
import RecyclePreviewModal from '../recycle/recycle-preview-modal.vue';

const modals = vi.hoisted(() => ({ options: [] as Record<string, any>[] }));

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
            h('div', slots.default?.()),
      },
      { close: vi.fn(), getData: () => ({}) },
    ];
  },
}));

vi.mock('@/components/office-preview/index.vue', () => ({
  default: { name: 'OfficePreview', template: '<div />' },
}));

const cases = [
  ['文档列表', DocumentPreviewModal],
  ['回收站', RecyclePreviewModal],
  ['公开分享', SharePreviewModal],
] as const;

describe('文档预览弹窗内容区', () => {
  beforeEach(() => {
    modals.options.length = 0;
  });

  it.each(cases)(
    '%s预览弹窗把滚动限定在内容区的 document-preview-content 上',
    (_name, component) => {
      const wrapper = mount(component as any);

      expect(modals.options.at(-1)?.contentClass).toBe(
        'document-preview-content',
      );

      wrapper.unmount();
    },
  );
});
