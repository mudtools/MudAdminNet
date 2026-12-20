import type { DocumentItem } from '@/api/document/model';

import type { Ref } from 'vue';

import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h, nextTick, ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentCardActions from '../document-card-actions.vue';
import { useToolbarOverflow } from '../use-toolbar-overflow';

vi.mock('@vueuse/core', () => ({ useResizeObserver: () => {} }));
vi.mock('antdv-next', async () => {
  const { h: render } = await import('vue');
  return {
    Button: {
      props: ['danger', 'disabled', 'size', 'type'],
      emits: ['click'],
      setup:
        (_props: any, { attrs, emit, slots }: any) =>
        () =>
          render(
            'button',
            {
              'data-toolbar-key': attrs['data-toolbar-key'],
              onClick: () => emit('click'),
            },
            slots.default?.(),
          ),
    },
    Dropdown: {
      props: ['menu'],
      setup:
        (props: any, { slots }: any) =>
        () =>
          render('div', [
            slots.default?.(),
            ...((props.menu?.items ?? []) as any[]).map((item) =>
              render(
                'button',
                {
                  'data-overflow': item.key,
                  onClick: () => props.menu?.onClick?.({ key: item.key }),
                },
                item.label,
              ),
            ),
          ]),
    },
    Modal: { confirm: vi.fn() },
    Popconfirm: {
      emits: ['confirm'],
      setup:
        (_: unknown, { emit, slots }: any) =>
        () =>
          render('div', [
            slots.default?.(),
            render(
              'button',
              { class: 'confirm', onClick: () => emit('confirm') },
              'confirm',
            ),
          ]),
    },
  };
});

function makeRecord(overrides: Partial<DocumentItem> = {}): DocumentItem {
  return {
    categoryId: '1',
    code: 'DOC-1',
    contentType: 'application/pdf',
    createTime: '2026-01-01T00:00:00Z',
    fileSize: '1024',
    fileSuffix: 'pdf',
    id: '9007199254740993',
    knowledgeImports: [],
    name: '文档一',
    ownerId: 'user-1',
    status: 'Published',
    tagIds: [],
    tags: [],
    version: 1,
    ...overrides,
  } as DocumentItem;
}

const allFlags = {
  canArchive: true,
  canDownload: true,
  canEdit: true,
  canPreview: true,
  canPublish: true,
  canRemove: true,
  canSetPermission: true,
  canShare: true,
};

beforeEach(() => {
  vi.clearAllMocks();
});

describe('文档卡片操作区', () => {
  it('按动作模型渲染全部可用操作并透传点击事件', async () => {
    const wrapper = mount(DocumentCardActions, {
      props: { ...allFlags, record: makeRecord() },
    });
    await flushPromises();

    const keys = wrapper
      .findAll('button[data-toolbar-key]')
      .map((item) => item.attributes('data-toolbar-key'));
    expect(keys).toEqual([
      'preview',
      'download',
      'edit',
      'status',
      'share',
      'permission',
      'knowledge',
      'remove',
    ]);

    const downloadButton = wrapper.find('button[data-toolbar-key="download"]');
    await downloadButton.trigger('click');
    expect(wrapper.emitted('download')?.at(-1)).toEqual([makeRecord()]);

    wrapper.unmount();
  });

  it('allowedActions 只读时仅保留预览', async () => {
    const wrapper = mount(DocumentCardActions, {
      props: {
        ...allFlags,
        record: makeRecord({ allowedActions: ['view'] }),
      },
    });
    await flushPromises();

    const keys = wrapper
      .findAll('button[data-toolbar-key]')
      .map((item) => item.attributes('data-toolbar-key'));
    expect(keys).toEqual(['preview']);
    wrapper.unmount();
  });

  it('删除走 Popconfirm 二次确认后透传 remove 事件', async () => {
    const wrapper = mount(DocumentCardActions, {
      props: { ...allFlags, record: makeRecord() },
    });
    await flushPromises();

    await wrapper.find('button.confirm').trigger('click');

    expect(wrapper.emitted('remove')?.at(-1)).toEqual([makeRecord()]);
    wrapper.unmount();
  });
});

describe('工具栏溢出收纳', () => {
  it('无布局环境不隐藏任何动作，保证首屏与测试稳定', async () => {
    const hidden: Ref<string[]> = ref([]);
    const Harness = defineComponent({
      setup() {
        const containerRef = ref<HTMLElement>();
        const result = useToolbarOverflow(containerRef);
        hidden.value = result.hiddenKeys.value;
        return () =>
          h('div', { ref: containerRef, style: { width: '100px' } }, [
            h('span', { 'data-toolbar-key': 'a' }, 'a'),
            h('span', { 'data-toolbar-key': 'b' }, 'b'),
          ]);
      },
    });
    mount(Harness, { attachTo: document.body });
    await nextTick();
    await flushPromises();

    expect(hidden.value).toEqual([]);
  });
});
