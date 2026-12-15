import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import KnowledgeChunksDrawer from '../knowledge-chunks-drawer.vue';

const api = vi.hoisted(() => ({ aiKnowledgeChunks: vi.fn() }));
vi.mock('@/api/ai/knowledge', () => api);

// 原文视图自带下载/预览链路，抽屉测试只关心「打开并带上区间」，故 stub
vi.mock('../source-viewer-modal.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'SourceViewerModal',
      props: ['documentId', 'fileName', 'focus', 'knowledgeId', 'open'],
      setup(props: any) {
        return () =>
          h(
            'div',
            { class: 'source-viewer' },
            String(props.focus?.startPosition),
          );
      },
    },
  };
});

const tKey = vi.hoisted(() => (key: string) => key);
vi.mock('@mud/ui/locales', () => ({ useI18n: () => ({ t: tKey }) }));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => slots.default?.();
    },
  });
  return {
    Alert: passthrough('Alert', ['message', 'type', 'showIcon']),
    Button: {
      name: 'Button',
      props: ['size', 'type'],
      emits: ['click'],
      setup(_: unknown, { slots, emit }: any) {
        return () =>
          h('button', { onClick: () => emit('click') }, slots.default?.());
      },
    },
    Drawer: {
      name: 'Drawer',
      props: ['open', 'title', 'size'],
      setup(_: unknown, { slots }: any) {
        return () => h('div', { class: 'drawer' }, slots.default?.());
      },
    },
    Empty: {
      name: 'Empty',
      props: ['description'],
      setup(props: any) {
        return () => h('div', { class: 'empty' }, props.description);
      },
    },
    Input: {
      name: 'Input',
      props: ['value', 'placeholder', 'allowClear'],
      emits: ['update:value', 'pressEnter'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            value: props.value,
            onInput: (event: any) => emit('update:value', event.target.value),
          });
      },
    },
    Spin: passthrough('Spin', ['spinning']),
    Table: {
      name: 'Table',
      props: [
        'columns',
        'dataSource',
        'loading',
        'pagination',
        'rowKey',
        'rowClassName',
        'scroll',
        'size',
        'onChange',
      ],
      setup(props: any) {
        return () =>
          h('div', {
            class: 'table',
            'data-loading': String(Boolean(props.loading)),
            'data-scroll-y': (props.scroll as { y?: string })?.y ?? '',
          });
      },
    },
    Tag: passthrough('Tag', ['color']),
    Tooltip: passthrough('Tooltip', ['title']),
  };
});

const knowledgeId = 'k1';

function mountDrawer(props: Record<string, unknown> = {}) {
  return mount(KnowledgeChunksDrawer, {
    props: {
      documentId: 100,
      fileName: 'a.pdf',
      knowledgeId,
      open: true,
      ...props,
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  api.aiKnowledgeChunks.mockResolvedValue({ rows: [], total: 0 });
});

describe('知识分段抽屉', () => {
  it('无关键词且无分段时显示「暂无分段」', async () => {
    const wrapper = mountDrawer();
    await flushPromises();
    expect(api.aiKnowledgeChunks).toHaveBeenCalledWith(knowledgeId, 100, {
      keyword: undefined,
      pageNum: 1,
      pageSize: 20,
    });
    expect(wrapper.find('.empty').text()).toBe('该文档暂无分段');
  });

  it('关键词过滤无结果时显示「无匹配」文案', async () => {
    const wrapper = mountDrawer();
    await flushPromises();
    await wrapper.find('input').setValue('foo');
    await wrapper.find('button').trigger('click');
    await flushPromises();
    expect(api.aiKnowledgeChunks).toHaveBeenLastCalledWith(knowledgeId, 100, {
      keyword: 'foo',
      pageNum: 1,
      pageSize: 20,
    });
    expect(wrapper.find('.empty').text()).toBe('没有匹配该关键词的分段');
  });

  it('分段表格占满抽屉剩余高度并由表体内部滚动，分页贴底', async () => {
    api.aiKnowledgeChunks.mockResolvedValue({
      rows: [{ chunkNo: 1, content: '正文', id: 1 }],
      total: 100,
    });
    const wrapper = mountDrawer();
    await flushPromises();

    const region = wrapper.find('.chunks-table-region');
    expect(region.exists()).toBe(true);
    expect(region.classes()).toEqual(
      expect.arrayContaining(['flex', 'min-h-0', 'flex-1', 'flex-col']),
    );
    const table = wrapper.find('.table');
    expect(table.attributes('data-scroll-y')).toBe('100%');
    expect(table.attributes('data-loading')).toBe('false');
  });

  it('传入 focusChunkId 时先精确定位再按 chunkNo 估算上下文页', async () => {
    api.aiKnowledgeChunks
      .mockResolvedValueOnce({ rows: [{ chunkNo: 45, id: 500 }], total: 1 })
      .mockResolvedValueOnce({
        rows: [
          { chunkNo: 44, id: 499 },
          { chunkNo: 45, id: 500 },
        ],
        total: 100,
      });
    mountDrawer({ focusChunkId: 500 });
    await flushPromises();
    expect(api.aiKnowledgeChunks).toHaveBeenNthCalledWith(1, knowledgeId, 100, {
      chunkId: 500,
      pageNum: 1,
      pageSize: 1,
    });
    // chunkNo 45 / pageSize 20 → 第 3 页
    expect(api.aiKnowledgeChunks).toHaveBeenNthCalledWith(2, knowledgeId, 100, {
      keyword: undefined,
      pageNum: 3,
      pageSize: 20,
    });
  });
});
