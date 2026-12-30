import type { RecallTarget } from '../recall-target';

import { flushPromises, mount } from '@vue/test-utils';

import { downloadFileFromBlob } from '@/utils/download';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import RecallWorkbench from '../recall-workbench.vue';

const state = vi.hoisted(() => ({
  message: {
    error: vi.fn(),
    info: vi.fn(),
    success: vi.fn(),
    warning: vi.fn(),
  },
}));

const api = vi.hoisted(() => ({
  aiKnowledgeLimits: vi.fn(),
  aiKnowledgePreview: vi.fn(),
  aiKnowledgePreviewExport: vi.fn(),
  aiKnowledgePreviewExportMulti: vi.fn(),
  aiKnowledgeRerankModels: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('@/utils/download', () => ({
  downloadFileFromBlob: vi.fn(),
}));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => h('div', { class: name.toLowerCase() }, slots.default?.());
    },
  });
  const TextArea = {
    name: 'TextArea',
    props: ['maxlength', 'placeholder', 'rows', 'value'],
    emits: ['update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h('textarea', {
          onInput: (event: any) => emit('update:value', event.target.value),
          value: props.value,
        });
    },
  };
  const Input = Object.assign(
    {
      name: 'Input',
      props: ['disabled', 'placeholder', 'value'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            class: 'input',
            disabled: props.disabled,
            onInput: (event: any) => emit('update:value', event.target.value),
            placeholder: props.placeholder,
            value: props.value ?? '',
          });
      },
    },
    { TextArea },
  );
  const Select = {
    name: 'Select',
    props: [
      'allowClear',
      'loading',
      'optionFilterProp',
      'options',
      'placeholder',
      'showSearch',
      'value',
    ],
    emits: ['change', 'update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h(
          'select',
          {
            class: 'select',
            onChange: (event: any) => {
              const value = event.target.value || undefined;
              emit('update:value', value);
              emit('change', value);
            },
            value: props.value ?? '',
          },
          [
            h('option', { value: '' }, props.placeholder ?? ''),
            ...(props.options ?? []).map((option: any) =>
              h('option', { value: option.value }, option.label),
            ),
          ],
        );
    },
  };
  return {
    Alert: {
      name: 'Alert',
      props: ['message', 'type', 'showIcon'],
      setup(props: any) {
        return () => h('div', { class: 'alert' }, props.message);
      },
    },
    Button: {
      name: 'Button',
      props: ['disabled', 'loading', 'size', 'type'],
      emits: ['click'],
      setup(_: unknown, { emit, slots }: any) {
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
    Input,
    InputNumber: passthrough('InputNumber', [
      'max',
      'min',
      'placeholder',
      'step',
      'value',
    ]),
    message: state.message,
    Segmented: {
      name: 'Segmented',
      props: ['options', 'size', 'value'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h(
            'div',
            { class: 'segmented' },
            (props.options ?? []).map((option: any) =>
              h(
                'span',
                {
                  class: 'segmented-label',
                  onClick: () => emit('update:value', option.value),
                },
                option.label,
              ),
            ),
          );
      },
    },
    Select,
    Switch: {
      name: 'Switch',
      props: ['checked', 'size'],
      emits: ['update:checked'],
      setup(props: any, { emit }: any) {
        return () =>
          h(
            'button',
            {
              class: 'switch',
              onClick: () => emit('update:checked', !props.checked),
            },
            String(props.checked ?? false),
          );
      },
    },
    Tag: passthrough('Tag', ['color']),
    Tooltip: passthrough('Tooltip', ['title']),
  };
});

const chunksDrawerStub = {
  name: 'KnowledgeChunksDrawer',
  props: ['documentId', 'fileName', 'focusChunkId', 'knowledgeId', 'open'],
  template: '<div class="chunks" />',
};

function makeItem(
  score: number,
  knowledgeId: string,
  knowledgeName: string,
  chunkId: string,
) {
  return {
    chunkId,
    documentCode: `DOC-${chunkId}`,
    documentId: Number(chunkId) + 1000,
    fileName: `${knowledgeName}.pdf`,
    heading: null,
    knowledgeId,
    knowledgeName,
    page: null,
    score,
    snippet: `片段 ${chunkId}`,
    startPosition: 0,
    endPosition: 10,
  };
}

function mountWorkbench(targets: RecallTarget[]) {
  return mount(RecallWorkbench, {
    global: { stubs: { KnowledgeChunksDrawer: chunksDrawerStub } },
    props: {
      canRead: true,
      showExport: false,
      targets,
    },
  });
}

async function runQuery(wrapper: ReturnType<typeof mountWorkbench>) {
  await wrapper.find('textarea').setValue('如何报销');
  const button = wrapper
    .findAll('button')
    .find((node) => node.text() === '测试召回');
  if (!button) {
    throw new Error('未找到测试召回按钮');
  }
  await button.trigger('click');
  await flushPromises();
}

beforeEach(() => {
  vi.clearAllMocks();
  api.aiKnowledgeLimits.mockResolvedValue({
    allowedExtensions: ['.pdf'],
    defaultThreshold: 0.2,
    defaultTopK: 5,
    maxDocumentBytes: 10_000_000,
  });
  api.aiKnowledgePreview.mockResolvedValue({
    elapsedMilliseconds: 8,
    items: [],
    trace: null,
  });
  api.aiKnowledgePreviewExport.mockResolvedValue(new Blob(['x']));
  api.aiKnowledgePreviewExportMulti.mockResolvedValue(new Blob(['x']));
  api.aiKnowledgeRerankModels.mockResolvedValue([]);
});

describe('召回工作台（跨库对比实现）', () => {
  it('多库结果按分数降序平铺并展示库名', async () => {
    api.aiKnowledgePreview.mockResolvedValue({
      elapsedMilliseconds: 8,
      items: [
        makeItem(0.2, '1', '制度库', '11'),
        makeItem(0.9, '2', '财务库', '22'),
        makeItem(0.5, '1', '制度库', '13'),
      ],
      trace: null,
    });
    const wrapper = mountWorkbench([
      { id: '1', name: '制度库', readyCount: 1 },
      { id: '2', name: '财务库', readyCount: 1 },
    ]);
    await flushPromises();
    await runQuery(wrapper);

    const cards = wrapper.findAll('.cursor-pointer');
    expect(cards).toHaveLength(3);
    const scores = cards.map((card) =>
      card
        .find('.tag')
        .text()
        .replace(/[^\d.]/g, ''),
    );
    expect(scores).toEqual(['0.900', '0.500', '0.200']);
    expect(cards[0]?.text()).toContain('财务库');
  });

  it('多库模式隐藏元数据过滤构造器，单库模式可用', async () => {
    const multi = mountWorkbench([
      { id: '1', name: '制度库', readyCount: 1 },
      { id: '2', name: '财务库', readyCount: 1 },
    ]);
    await flushPromises();
    expect(multi.text()).not.toContain('添加条件');

    const single = mountWorkbench([
      {
        id: '1',
        metadataSchemaJson: JSON.stringify([{ key: '密级' }]),
        name: '制度库',
        readyCount: 1,
      },
    ]);
    await flushPromises();
    expect(single.text()).toContain('添加条件');
  });

  it('分组视图：组间按组内最高分降序、组内按分数降序', async () => {
    api.aiKnowledgePreview.mockResolvedValue({
      elapsedMilliseconds: 8,
      items: [
        makeItem(0.4, '1', '制度库', '11'),
        makeItem(0.9, '2', '财务库', '22'),
        makeItem(0.5, '1', '制度库', '13'),
      ],
      trace: null,
    });
    const wrapper = mountWorkbench([
      { id: '1', name: '制度库', readyCount: 1 },
      { id: '2', name: '财务库', readyCount: 1 },
    ]);
    await flushPromises();
    await runQuery(wrapper);

    const groupLabel = wrapper
      .findAll('.segmented-label')
      .find((node) => node.text() === '按库分组');
    await groupLabel?.trigger('click');
    await flushPromises();

    // 组标题顺序：财务库（组内最高 0.9）在前，制度库（0.5）在后
    const groupHeadings = wrapper
      .findAll('.text-muted-foreground.text-xs.font-medium')
      .map((node) => node.text());
    expect(groupHeadings).toEqual(['财务库', '制度库']);

    const cards = wrapper.findAll('.cursor-pointer');
    expect(cards).toHaveLength(3);
    const scores = cards.map((card) =>
      card
        .find('.tag')
        .text()
        .replace(/[^\d.]/g, ''),
    );
    expect(scores).toEqual(['0.900', '0.500', '0.400']);
  });

  it('停用库在提交前本地拦截，不发起召回请求', async () => {
    const wrapper = mountWorkbench([
      { enabled: false, id: '1', name: '停用库', readyCount: 1 },
    ]);
    await flushPromises();
    await runQuery(wrapper);

    expect(state.message.error).toHaveBeenCalledWith('知识库已停用：停用库');
    expect(api.aiKnowledgePreview).not.toHaveBeenCalled();
  });

  it('向量模型不可用的库在提交前本地拦截，文案与停用区分', async () => {
    const wrapper = mountWorkbench([
      {
        embeddingModelUnavailable: true,
        id: '1',
        name: '模型失效库',
        readyCount: 1,
      },
    ]);
    await flushPromises();
    await runQuery(wrapper);

    expect(state.message.error).toHaveBeenCalledWith(
      '向量模型不可用：模型失效库',
    );
    expect(api.aiKnowledgePreview).not.toHaveBeenCalled();
  });

  it('召回载荷携带全部选中库 id', async () => {
    const wrapper = mountWorkbench([
      { id: '1', name: '制度库', readyCount: 1 },
      { id: '2', name: '财务库', readyCount: 1 },
    ]);
    await flushPromises();
    await runQuery(wrapper);

    expect(api.aiKnowledgePreview).toHaveBeenCalledWith(
      expect.objectContaining({ knowledgeIds: ['1', '2'] }),
    );
  });

  it('查询增强开关仅在库级开启时出现，默认关闭且随载荷提交', async () => {
    const disabled = mountWorkbench([
      { id: '1', name: '制度库', readyCount: 1 },
    ]);
    await flushPromises();
    expect(disabled.text()).not.toContain('查询增强');

    const wrapper = mountWorkbench([
      {
        id: '1',
        name: '制度库',
        queryExpansionEnabled: true,
        readyCount: 1,
      },
    ]);
    await flushPromises();
    expect(wrapper.text()).toContain('查询增强');
    await runQuery(wrapper);
    expect(api.aiKnowledgePreview).toHaveBeenLastCalledWith(
      expect.objectContaining({ enableQueryExpansion: false }),
    );

    await wrapper.find('.switch').trigger('click');
    await runQuery(wrapper);
    expect(api.aiKnowledgePreview).toHaveBeenLastCalledWith(
      expect.objectContaining({ enableQueryExpansion: true }),
    );
  });

  it('多库导出走多库端点，载荷与文件名按库数生成', async () => {
    api.aiKnowledgePreview.mockResolvedValue({
      elapsedMilliseconds: 8,
      items: [
        makeItem(0.9, '1', '制度库', '11'),
        makeItem(0.5, '2', '财务库', '22'),
      ],
      trace: null,
    });
    const wrapper = mount(RecallWorkbench, {
      global: { stubs: { KnowledgeChunksDrawer: chunksDrawerStub } },
      props: {
        canRead: true,
        showExport: true,
        targets: [
          { id: '1', name: '制度库', readyCount: 1 },
          { id: '2', name: '财务库', readyCount: 1 },
        ],
      },
    });
    await flushPromises();
    await runQuery(wrapper);

    const button = wrapper
      .findAll('button')
      .find((node) => node.text() === '导出结果');
    await button?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgePreviewExportMulti).toHaveBeenCalledWith(
      expect.objectContaining({ knowledgeIds: ['1', '2'] }),
    );
    expect(api.aiKnowledgePreviewExport).not.toHaveBeenCalled();
    expect(downloadFileFromBlob).toHaveBeenCalledWith(
      expect.objectContaining({ fileName: '召回测试-多库-2.xlsx' }),
    );
  });

  it('单库导出仍走单库端点', async () => {
    api.aiKnowledgePreview.mockResolvedValue({
      elapsedMilliseconds: 8,
      items: [makeItem(0.9, '1', '制度库', '11')],
      trace: null,
    });
    const wrapper = mount(RecallWorkbench, {
      global: { stubs: { KnowledgeChunksDrawer: chunksDrawerStub } },
      props: {
        canRead: true,
        showExport: true,
        targets: [{ id: '1', name: '制度库', readyCount: 1 }],
      },
    });
    await flushPromises();
    await runQuery(wrapper);

    const button = wrapper
      .findAll('button')
      .find((node) => node.text() === '导出结果');
    await button?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgePreviewExport).toHaveBeenCalledWith(
      '1',
      expect.objectContaining({ knowledgeIds: ['1'] }),
    );
    expect(api.aiKnowledgePreviewExportMulti).not.toHaveBeenCalled();
  });

  it('召回失败时清空上一轮结果与耗时，不把旧命中误当本轮', async () => {
    api.aiKnowledgePreview
      .mockResolvedValueOnce({
        elapsedMilliseconds: 8,
        items: [makeItem(0.9, '1', '制度库', '11')],
        trace: null,
      })
      .mockRejectedValueOnce(new Error('boom'));
    const wrapper = mountWorkbench([
      { id: '1', name: '制度库', readyCount: 1 },
    ]);
    await flushPromises();
    await runQuery(wrapper);
    expect(wrapper.findAll('.cursor-pointer')).toHaveLength(1);

    await runQuery(wrapper);
    expect(wrapper.findAll('.cursor-pointer')).toHaveLength(0);
    expect(wrapper.text()).not.toContain('命中 1 条');
    expect(state.message.error).toHaveBeenCalled();
  });

  it('单库切多库时保留已选重排模型，不静默重置', async () => {
    api.aiKnowledgeRerankModels.mockResolvedValue([
      { displayName: 'RRF 重排', enabled: true, modelKey: 'rrf' },
    ]);
    const wrapper = mountWorkbench([
      {
        id: '1',
        name: '制度库',
        readyCount: 1,
        rerankModelKey: 'rrf',
      },
    ]);
    await flushPromises();
    expect(wrapper.findComponent({ name: 'Select' }).props('value')).toBe(
      'rrf',
    );

    await wrapper.setProps({
      targets: [
        {
          id: '1',
          name: '制度库',
          readyCount: 1,
          rerankModelKey: 'rrf',
        },
        { id: '2', name: '财务库', readyCount: 1 },
      ],
    });
    await flushPromises();
    expect(wrapper.findComponent({ name: 'Select' }).props('value')).toBe(
      'rrf',
    );
  });

  it('召回条数/阈值输入框以后端默认值占位，消除显示与提交口径差', async () => {
    const wrapper = mountWorkbench([
      { id: '1', name: '制度库', readyCount: 1 },
    ]);
    await flushPromises();

    const inputs = wrapper.findAllComponents({ name: 'InputNumber' });
    expect(inputs[0]?.props('placeholder')).toBe('5');
    expect(inputs[1]?.props('placeholder')).toBe('0.2');
  });

  it('多库模式在召回条数旁说明 TopK 为融合后总条数', async () => {
    const multi = mountWorkbench([
      { id: '1', name: '制度库', readyCount: 1 },
      { id: '2', name: '财务库', readyCount: 1 },
    ]);
    await flushPromises();
    const multiTitles = multi
      .findAllComponents({ name: 'Tooltip' })
      .map((node) => String(node.props('title')));
    expect(multiTitles.some((title) => title.includes('融合后的总条数'))).toBe(
      true,
    );

    const single = mountWorkbench([{ id: '1', name: '制度库', readyCount: 1 }]);
    await flushPromises();
    const singleTitles = single
      .findAllComponents({ name: 'Tooltip' })
      .map((node) => String(node.props('title')));
    expect(singleTitles.some((title) => title.includes('融合后的总条数'))).toBe(
      false,
    );
  });

  it('无 ReadBit 时不打开分段抽屉', async () => {
    api.aiKnowledgePreview.mockResolvedValue({
      elapsedMilliseconds: 8,
      items: [makeItem(0.9, '1', '制度库', '11')],
      trace: null,
    });
    const wrapper = mount(RecallWorkbench, {
      global: { stubs: { KnowledgeChunksDrawer: chunksDrawerStub } },
      props: {
        canRead: false,
        showExport: false,
        targets: [{ id: '1', name: '制度库', readyCount: 1 }],
      },
    });
    await flushPromises();
    await runQuery(wrapper);

    await wrapper.find('.cursor-default').trigger('click');
    const drawer = wrapper.findComponent({ name: 'KnowledgeChunksDrawer' });
    expect(drawer.props('open')).toBe(false);
  });

  it('无 ReadBit 时卡片去掉手型且点击给出明确提示', async () => {
    api.aiKnowledgePreview.mockResolvedValue({
      elapsedMilliseconds: 8,
      items: [makeItem(0.9, '1', '制度库', '11')],
      trace: null,
    });
    const wrapper = mount(RecallWorkbench, {
      global: { stubs: { KnowledgeChunksDrawer: chunksDrawerStub } },
      props: {
        canRead: false,
        showExport: false,
        targets: [{ id: '1', name: '制度库', readyCount: 1 }],
      },
    });
    await flushPromises();
    await runQuery(wrapper);

    const card = wrapper.find('.cursor-default');
    expect(card.exists()).toBe(true);
    await card.trigger('click');

    expect(state.message.info).toHaveBeenCalledWith(
      '无原文查看权限，仅展示命中片段',
    );
    const drawer = wrapper.findComponent({ name: 'KnowledgeChunksDrawer' });
    expect(drawer.props('open')).toBe(false);
  });

  it('召回轨迹展示粗排池 / Knn 二段候选与词项相似度', async () => {
    api.aiKnowledgePreview
      .mockResolvedValueOnce({
        elapsedMilliseconds: 8,
        items: [makeItem(0.9, '1', '制度库', '11')],
        trace: {
          channels: [{ channel: 'vector', hitCount: 3 }],
          stages: [{ after: 2, before: 3, stage: 'fusion' }],
        },
      })
      .mockResolvedValueOnce({
        elapsedMilliseconds: 8,
        items: [makeItem(0.9, '1', '制度库', '11')],
        trace: {
          channels: [{ channel: 'vector', hitCount: 3 }],
          coarseTopK: 512,
          knnSecondPassIds: 2,
          stages: [{ after: 2, before: 3, stage: 'fusion' }],
          termSimilarities: {
            900: 0.16666666666666666,
            901: 0,
          },
        },
      });
    const wrapper = mountWorkbench([
      { id: '1', name: '制度库', readyCount: 1 },
    ]);
    await flushPromises();

    // 未开启轨迹时只有通道/阶段，没有三段式元信息
    await runQuery(wrapper);
    expect(wrapper.text()).toContain('后处理阶段');
    expect(wrapper.text()).not.toContain('粗排池');

    await wrapper.find('.switch').trigger('click');
    await runQuery(wrapper);
    const text = wrapper.text();
    expect(text).toContain('粗排池：512');
    expect(text).toContain('Knn 二段候选：2');
    expect(text).toContain('词项相似度');
    expect(text).toContain('900 · 0.167');
    expect(text).toContain('901 · 0.000');
  });

  it('换库后较早的召回响应晚到不写入新目标结果', async () => {
    let resolveFirst: ((value: any) => void) | undefined;
    api.aiKnowledgePreview.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveFirst = resolve;
        }),
    );
    const wrapper = mountWorkbench([
      { id: '1', name: '制度库', readyCount: 1 },
    ]);
    await flushPromises();
    await wrapper.find('textarea').setValue('如何报销');
    await wrapper
      .findAll('button')
      .find((node) => node.text() === '测试召回')
      ?.trigger('click');

    await wrapper.setProps({
      targets: [{ id: '2', name: '财务库', readyCount: 1 }],
    });
    await flushPromises();
    resolveFirst?.({
      elapsedMilliseconds: 8,
      items: [makeItem(0.9, '1', '制度库', '11')],
      trace: null,
    });
    await flushPromises();

    expect(wrapper.findAll('.cursor-pointer')).toHaveLength(0);
  });
});
