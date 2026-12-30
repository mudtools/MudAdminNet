import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import KnowledgeChunksDrawer from '../knowledge-chunks-drawer.vue';

const api = vi.hoisted(() => ({
  aiKnowledgeChunks: vi.fn(),
  aiKnowledgeDownload: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => api);

const downloadMock = vi.hoisted(() => ({ fileFromBlob: vi.fn() }));
vi.mock('@/utils/download', () => ({
  downloadFileFromBlob: downloadMock.fileFromBlob,
}));

// 原文内容区在 @mud/ai，这里只验证抽屉的视图切换与定位透传
vi.mock('@mud/ai/views', async () => {
  const { h } = await import('vue');
  return {
    CitationSourceContent: {
      name: 'CitationSourceContent',
      props: ['download', 'fileName', 'focus', 'loadBlob', 'resetKey'],
      setup(props: any) {
        return () =>
          h(
            'div',
            {
              class: 'source-content',
              'data-download': String(Boolean(props.download)),
              'data-file': props.fileName,
              'data-focus': String(props.focus?.startPosition ?? ''),
              'data-reset': String(props.resetKey ?? ''),
            },
            `${props.fileName ?? ''}|${props.focus?.startPosition ?? ''}`,
          );
      },
    },
  };
});

const tKey = vi.hoisted(() => (key: string) => key);
vi.mock('@mud/ui/locales', () => ({ useMudI18n: () => ({ t: tKey }) }));

const messageMock = vi.hoisted(() => ({ error: vi.fn(), info: vi.fn() }));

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
      props: ['loading', 'size', 'type'],
      emits: ['click'],
      setup(_: unknown, { slots, emit }: any) {
        return () =>
          h('button', { onClick: (event: any) => emit('click', event) }, [
            slots.icon?.(),
            slots.default?.(),
          ]);
      },
    },
    Drawer: {
      name: 'Drawer',
      props: ['open', 'title', 'size', 'styles'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'div',
            {
              class: 'drawer',
              'data-styles': JSON.stringify(props.styles ?? {}),
            },
            [
              h('div', { class: 'drawer-title' }, slots.title?.()),
              h('div', { class: 'drawer-extra' }, slots.extra?.()),
              h('div', { class: 'drawer-body' }, slots.default?.()),
            ],
          );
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
    Segmented: {
      name: 'Segmented',
      props: ['value', 'options'],
      emits: ['update:value'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'div',
            { class: 'segmented', 'data-value': String(props.value ?? '') },
            (
              (props.options ?? []) as Array<{ label: string; value: string }>
            ).map((option) =>
              h(
                'button',
                {
                  class: 'segmented-item',
                  'data-option': option.value,
                  onClick: () => emit('update:value', option.value),
                },
                [slots.iconRender?.(option), option.label],
              ),
            ),
          );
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
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'div',
            {
              class: 'table',
              'data-loading': String(Boolean(props.loading)),
              'data-scroll-y': (props.scroll as { y?: string })?.y ?? '',
            },
            ((props.dataSource ?? []) as any[]).flatMap((record: any) =>
              ((props.columns ?? []) as any[]).map((column: any) =>
                h(
                  'div',
                  {
                    class: 'table-cell',
                    'data-column': String(column.key ?? ''),
                  },
                  slots.bodyCell?.({ column, record }),
                ),
              ),
            ),
          );
      },
    },
    Tag: passthrough('Tag', ['color']),
    Tooltip: passthrough('Tooltip', ['title']),
    message: messageMock,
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
  api.aiKnowledgeDownload.mockResolvedValue(new Blob(['bytes']));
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
      .mockResolvedValueOnce({
        rows: [{ chunkNo: 45, content: '目标分段', id: 500 }],
        total: 1,
      })
      .mockResolvedValueOnce({
        rows: [
          { chunkNo: 44, content: '前一段', id: 499 },
          { chunkNo: 45, content: '目标分段', id: 500 },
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

  it('无原文能力位时不展示视图切换与「查看原文」入口', async () => {
    api.aiKnowledgeChunks.mockResolvedValue({
      rows: [{ chunkNo: 1, content: '正文', id: 1 }],
      total: 1,
    });
    const wrapper = mountDrawer();
    await flushPromises();

    expect(wrapper.find('.segmented').exists()).toBe(false);
    expect(
      wrapper.findAll('button').some((btn) => btn.text().trim() === '查看原文'),
    ).toBe(false);
  });

  it('原文视图按需挂载：切换与下载按钮在标题栏，内容区自适应剩余高度，切回分段保留状态', async () => {
    const wrapper = mountDrawer({
      canDownloadOriginal: true,
      canViewOriginal: true,
      fileName: 'a.pdf',
    });
    await flushPromises();

    const extra = wrapper.find('.drawer-extra');
    expect(extra.find('.segmented').exists()).toBe(true);
    expect(wrapper.find('.drawer-body').find('.segmented').exists()).toBe(
      false,
    );
    expect(wrapper.find('.source-content').exists()).toBe(false);
    for (const option of ['chunks', 'original']) {
      expect(
        extra
          .find(`.segmented-item[data-option="${option}"]`)
          .find('.anticon')
          .exists(),
      ).toBe(true);
    }

    const titleArea = wrapper.find('.drawer-title');
    const downloadBtn = () =>
      titleArea.findAll('button').find((btn) => btn.text().trim() === '下载');
    expect(extra.findAll('button').length).toBe(2);
    expect(downloadBtn()).toBeUndefined();

    await extra
      .find('.segmented-item[data-option="original"]')
      .trigger('click');
    await flushPromises();

    const content = wrapper.find('.source-content');
    expect(content.exists()).toBe(true);
    expect(content.attributes('data-file')).toBe('a.pdf');
    expect(content.attributes('data-focus')).toBe('');
    expect(content.attributes('data-reset')).toBe('k1:100');
    expect(content.attributes('data-download')).toBe('false');
    expect(downloadBtn()).toBeDefined();
    expect(downloadBtn()?.find('.anticon').exists()).toBe(true);
    expect(titleArea.text()).toContain('下载');

    const rawStyles = wrapper.find('.drawer').attributes('data-styles') ?? '{}';
    const bodyStyle = JSON.parse(rawStyles).body;
    expect(bodyStyle).toMatchObject({
      display: 'flex',
      flexDirection: 'column',
      overflow: 'hidden',
    });

    api.aiKnowledgeDownload.mockClear();
    await downloadBtn()?.trigger('click');
    await flushPromises();
    expect(api.aiKnowledgeDownload).toHaveBeenCalledWith(knowledgeId, 100);
    expect(downloadMock.fileFromBlob).toHaveBeenCalledWith({
      fileName: 'a.pdf',
      source: expect.any(Blob),
    });

    await extra.find('.segmented-item[data-option="chunks"]').trigger('click');
    await flushPromises();
    // v-show 保留挂载：切回分段再回来不重复读取字节；分段视图隐藏下载按钮
    expect(wrapper.find('.source-content').exists()).toBe(true);
    expect(downloadBtn()).toBeUndefined();
  });

  it('点击分段「查看原文」切到原文视图并带上字符区间定位', async () => {
    api.aiKnowledgeChunks.mockResolvedValue({
      rows: [
        {
          chunkNo: 1,
          content: '正文片段',
          endPosition: 8,
          id: 1,
          page: null,
          startPosition: 4,
        },
      ],
      total: 1,
    });
    const wrapper = mountDrawer({
      canDownloadOriginal: false,
      canViewOriginal: true,
      fileName: 'a.txt',
    });
    await flushPromises();

    const locate = wrapper
      .findAll('button')
      .find((button) => button.text().trim() === '查看原文');
    expect(locate).toBeDefined();
    await locate?.trigger('click');
    await flushPromises();

    const content = wrapper.find('.source-content');
    expect(content.exists()).toBe(true);
    expect(content.attributes('data-file')).toBe('a.txt');
    expect(content.attributes('data-focus')).toBe('4');
    expect(content.attributes('data-download')).toBe('false');
  });

  it('关闭抽屉后在途分段请求不回写旧结果', async () => {
    let resolveFirst: ((value: any) => void) | undefined;
    api.aiKnowledgeChunks.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveFirst = resolve;
        }),
    );
    const wrapper = mountDrawer();
    await flushPromises();

    await wrapper.setProps({ open: false });
    resolveFirst?.({
      rows: [{ chunkNo: 1, content: '旧结果', id: 1 }],
      total: 1,
    });
    await flushPromises();
    await wrapper.setProps({ open: true });
    await flushPromises();

    expect(wrapper.text()).not.toContain('旧结果');
  });

  it('chunkId 与关键词都未命中时按 focusPage 页码筛选回退定位', async () => {
    api.aiKnowledgeChunks
      .mockResolvedValueOnce({ rows: [], total: 0 })
      .mockResolvedValueOnce({ rows: [], total: 0 })
      .mockResolvedValueOnce({
        rows: [{ chunkNo: 7, content: '第 3 页内容', id: 700 }],
        total: 1,
      });
    const wrapper = mountDrawer({
      focusChunkId: 500,
      focusKeyword: '原引用片段',
      focusPage: 3,
    });
    await flushPromises();

    expect(api.aiKnowledgeChunks).toHaveBeenNthCalledWith(2, knowledgeId, 100, {
      keyword: '原引用片段',
      pageNum: 1,
      pageSize: 20,
    });
    expect(api.aiKnowledgeChunks).toHaveBeenNthCalledWith(3, knowledgeId, 100, {
      keyword: undefined,
      pageNum: 1,
      pageSize: 20,
      pageNumber: 3,
    });
    expect(wrapper.text()).toContain('第 3 页内容');
  });
});
