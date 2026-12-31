import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import CompileArtifactsDrawer from '../compile-artifacts-drawer.vue';

const api = vi.hoisted(() => ({ aiKnowledgeCompileArtifacts: vi.fn() }));
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('@mud/ui/locales', () => ({
  useMudI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('antdv-next', async () => {
  const { h: vueH } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () =>
        vueH('div', { class: name.toLowerCase() }, slots.default?.());
    },
  });
  return {
    Alert: {
      name: 'Alert',
      props: ['message', 'type'],
      setup(props: any, { slots }: any) {
        return () =>
          vueH(
            'div',
            { class: 'alert', 'data-type': String(props.type ?? '') },
            props.message ?? slots.default?.(),
          );
      },
    },
    Drawer: {
      name: 'Drawer',
      props: ['open', 'title', 'size'],
      setup(props: any, { slots }: any) {
        return () =>
          vueH('div', { class: 'drawer' }, [
            vueH('div', { class: 'drawer-title' }, props.title),
            vueH('div', { class: 'drawer-body' }, slots.default?.()),
          ]);
      },
    },
    Empty: {
      name: 'Empty',
      props: ['description'],
      setup(props: any) {
        return () =>
          vueH('div', { class: 'empty' }, String(props.description ?? ''));
      },
    },
    Segmented: {
      name: 'Segmented',
      props: ['value', 'options'],
      emits: ['change'],
      setup(props: any, { emit }: any) {
        return () =>
          vueH(
            'div',
            { class: 'segmented', 'data-value': String(props.value ?? '') },
            (
              (props.options ?? []) as Array<{ label: string; value: string }>
            ).map((option) =>
              vueH(
                'button',
                {
                  class: 'segment-option',
                  onClick: () => emit('change', option.value),
                },
                option.label,
              ),
            ),
          );
      },
    },
    Spin: passthrough('Spin', ['spinning']),
    Table: {
      name: 'Table',
      props: ['columns', 'dataSource', 'rowKey'],
      setup(props: any) {
        return () =>
          vueH(
            'div',
            {
              class: 'table',
              'data-rows': String((props.dataSource ?? []).length),
            },
            (props.columns ?? []).map((column: any) =>
              vueH(
                'div',
                { class: 'table-header', 'data-col': String(column.key) },
                column.title,
              ),
            ),
          );
      },
    },
    Tag: passthrough('Tag', ['color', 'size']),
  };
});

function artifacts(overrides: Record<string, unknown> = {}) {
  return {
    counts: { pageIndexRows: 2, structureNodes: 2, wikiEntries: 1 },
    documentId: '1',
    pages: [{ pageNo: 1, summary: '第一页摘要', title: '封面' }],
    status: 'ready',
    structureNodes: [
      {
        id: '10',
        level: 0,
        nodeType: 'chapter',
        orderNo: 1,
        pageNo: null,
        parentId: null,
        path: '第一章',
        summary: '总则',
        title: '第一章 总则',
      },
      {
        id: '11',
        level: 1,
        nodeType: 'section',
        orderNo: 1,
        pageNo: 2,
        parentId: '10',
        path: '第一章/1.1',
        summary: '适用范围',
        title: '1.1 适用范围',
      },
    ],
    truncated: false,
    wiki: [
      {
        keywords: ['制度', '适用范围'],
        refId: '10',
        scope: 'document',
        summary: '词条摘要',
        title: '适用范围',
      },
    ],
    ...overrides,
  } as any;
}

async function mountDrawer(open: boolean, payload: any = artifacts()) {
  api.aiKnowledgeCompileArtifacts.mockResolvedValue(payload);
  const wrapper = mount(CompileArtifactsDrawer, {
    props: {
      documentId: '1',
      fileName: '制度原文.pdf',
      knowledgeId: '77',
      open: false,
    },
  });
  await flushPromises();
  if (open) {
    await wrapper.setProps({ open: true });
    await flushPromises();
  }
  return wrapper;
}

beforeEach(() => {
  api.aiKnowledgeCompileArtifacts.mockReset();
});

describe('compile-artifacts-drawer', () => {
  it('打开时按文档加载产物并渲染结构树', async () => {
    const wrapper = await mountDrawer(true);

    expect(api.aiKnowledgeCompileArtifacts).toHaveBeenCalledWith('77', '1');

    const tree = wrapper.find('.drawer-body > div');
    expect(wrapper.text()).toContain('第一章 总则');
    expect(wrapper.text()).toContain('1.1 适用范围');
    // 两个节点类型标签 + 一个产物完整度标签
    expect(wrapper.findAll('.tag')).toHaveLength(3);
    expect(wrapper.text()).toContain('chapter');
    expect(wrapper.text()).toContain('section');
    expect(tree.exists()).toBe(true);
  });

  it('过期产物提示基于旧索引代次', async () => {
    const wrapper = await mountDrawer(
      true,
      artifacts({
        artifactIndexGeneration: 1,
        stale: true,
        targetReady: false,
      }),
    );

    expect(wrapper.text()).toContain('产物基于旧索引代次，正在重编');
  });

  it('截断时提示仅展示部分产物', async () => {
    const wrapper = await mountDrawer(true, artifacts({ truncated: true }));

    expect(wrapper.text()).toContain('产物超过展示上限，仅显示部分');
  });

  it('空产物展示空态而不是空表格', async () => {
    const wrapper = await mountDrawer(
      true,
      artifacts({
        pages: [],
        structureNodes: [],
        wiki: [],
      }),
    );

    expect(wrapper.find('.empty').exists()).toBe(true);
    expect(wrapper.text()).toContain('暂无编译产物');
  });

  it('切换到页码索引渲染对应分区', async () => {
    const wrapper = await mountDrawer(true);

    // 分区顺序：结构树 / 页码索引 / Wiki
    await wrapper.findAll('.segment-option')[1]?.trigger('click');
    await flushPromises();

    expect(wrapper.find('.table').attributes('data-rows')).toBe('1');
    expect(wrapper.find('[data-col="pageNo"]').exists()).toBe(true);
  });

  it('未打开时不请求产物', async () => {
    await mountDrawer(false);

    expect(api.aiKnowledgeCompileArtifacts).not.toHaveBeenCalled();
  });

  it('切换文档时丢弃过期响应，不展示上一文档产物', async () => {
    let resolveFirst: ((value: unknown) => void) | undefined;
    api.aiKnowledgeCompileArtifacts.mockReset();
    api.aiKnowledgeCompileArtifacts
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            resolveFirst = resolve;
          }),
      )
      .mockResolvedValueOnce(
        artifacts({
          documentId: '2',
          structureNodes: [
            {
              id: '20',
              level: 0,
              nodeType: 'chapter',
              orderNo: 1,
              pageNo: null,
              parentId: null,
              path: '新',
              summary: '',
              title: '新文档节点',
            },
          ],
        }),
      );
    const wrapper = mount(CompileArtifactsDrawer, {
      props: {
        documentId: '1',
        fileName: '制度原文.pdf',
        knowledgeId: '77',
        open: true,
      },
    });
    await flushPromises();
    await wrapper.setProps({ documentId: '2' });
    await flushPromises();
    expect(wrapper.text()).toContain('新文档节点');

    resolveFirst?.(artifacts());
    await flushPromises();
    expect(wrapper.text()).toContain('新文档节点');
    expect(wrapper.text()).not.toContain('第一章 总则');
  });
});
