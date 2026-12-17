import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentsPage from '../index.vue';

const state = vi.hoisted(() => ({
  accessCodes: [] as string[],
  modalConfirm: vi.fn(),
  message: {
    error: vi.fn(),
    info: vi.fn(),
    success: vi.fn(),
    warning: vi.fn(),
  },
  push: vi.fn(),
}));

const api = vi.hoisted(() => ({
  aiKnowledgeCancelIndex: vi.fn(),
  aiKnowledgeCrossBatchRemove: vi.fn(),
  aiKnowledgeCrossBatchReprocess: vi.fn(),
  aiKnowledgeOpsDocuments: vi.fn(),
  aiKnowledgeOpsStatus: vi.fn(),
  aiKnowledgeOpsVectorDeletes: vi.fn(),
  aiKnowledgeResetVectorDelete: vi.fn(),
  aiKnowledgeOpsSummary: vi.fn(),
  aiKnowledgePreviewTargets: vi.fn(),
  aiKnowledgeRemoveDocument: vi.fn(),
  aiKnowledgeReprocess: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => api);

// 字典链路依赖运行时网络，队列页测试只关心展示与筛选调用点，用带标签的固定替身
const dictFixtures = vi.hoisted(() => {
  const rows = (items: Array<[string, string]>) =>
    items.map(([value, label]) => ({ label, value }));
  return {
    ai_knowledge_doc_status: rows([
      ['Pending', '待处理'],
      ['Processing', '处理中'],
      ['Ready', '已就绪'],
      ['Failed', '失败'],
      ['Cancelled', '已取消'],
    ]),
    ai_knowledge_ocr_failure_kind: rows([
      ['EngineUnavailable', 'OCR 引擎不可用'],
      ['BudgetExhausted', 'OCR 预算耗尽'],
      ['NoTextFound', '未识别到文本'],
      ['Unsupported', '文件格式不支持'],
      ['Corrupted', '文件损坏'],
      ['PageTimeout', '单页处理超时'],
    ]),
    ai_knowledge_ocr_mode: rows([
      ['Basic', '基础'],
      ['Enhanced', '增强'],
      ['Vision', '视觉'],
    ]),
    ai_knowledge_vector_sync_status: rows([
      ['Pending', '待同步'],
      ['Syncing', '同步中'],
      ['Synced', '已同步'],
      ['Failed', '同步失败'],
    ]),
  } as Record<string, Array<{ label: string; value: string }>>;
});

vi.mock('@/utils/dict', () => {
  function match(
    options: Array<{ label: string; value: string }>,
    value: unknown,
  ) {
    if (value === undefined || value === null) return undefined;
    const text = String(value);
    return options.find(
      (item) => String(item.value) === text || item.label === text,
    );
  }
  return {
    dictLabel: (
      options: Array<{ label: string; value: string }>,
      value?: null | number | string,
    ): string =>
      value === undefined || value === null
        ? ''
        : (match(options, value)?.label ?? String(value)),
    findDictOption: match,
    getDictOptions: (name: string) => dictFixtures[name] ?? [],
    isDictLoading: () => false,
  };
});

// 页面骨架依赖的 Page 容器来自 @/components barrel，测试只关心文档队列页自身编排
vi.mock('@/components', () => ({
  Page: {
    setup:
      (_: unknown, { slots }: { slots: Record<string, () => unknown> }) =>
      () =>
        h('main', null, slots.default?.() as never),
  },
}));

// 标准搜索组件来自 @/components/table barrel（会带入完整表单控件依赖），
// 这里只渲染工具栏并保留 submit / reset 事件，由用例直接驱动提交
vi.mock('@/components/table', () => ({
  SearchForm: {
    name: 'SearchForm',
    props: ['fields', 'keyword'],
    setup:
      (_: unknown, { slots }: { slots: Record<string, () => unknown> }) =>
      () =>
        h('div', { class: 'search-form' }, slots.toolbar?.() as never),
  },
}));

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: state.push }),
}));

vi.mock('@/components/access', () => ({
  useAccess: () => ({
    hasAccessByCodes: (codes: string[]) =>
      codes.some((code) => state.accessCodes.includes(code)),
  }),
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
  const resolvePaneContent = (pane: any) => {
    const children = pane?.children;
    if (typeof children === 'function') {
      return children();
    }
    return children?.default?.() ?? null;
  };

  return {
    Alert: {
      name: 'Alert',
      props: ['message', 'type'],
      setup(props: any, { slots }: any) {
        return () =>
          h('div', { class: 'alert' }, [
            h('span', { class: 'alert-message' }, props.message),
            slots.default?.(),
          ]);
      },
    },
    Button: {
      name: 'Button',
      props: ['danger', 'disabled', 'loading', 'size', 'type'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              class: 'button',
              disabled: props.disabled,
              onClick: () => emit('click'),
            },
            slots.default?.(),
          );
      },
    },
    Dropdown: {
      name: 'Dropdown',
      props: ['menu', 'trigger'],
      setup(props: any, { slots }: any) {
        return () =>
          h('div', { class: 'dropdown' }, [
            h('div', { class: 'dropdown-trigger' }, slots.default?.()),
            h(
              'div',
              { class: 'dropdown-menu' },
              (props.menu?.items ?? []).map((item: any) =>
                h(
                  'button',
                  {
                    class: [
                      'dropdown-item',
                      item.disabled ? 'is-disabled' : '',
                    ].join(' '),
                    'data-key': item.key,
                    disabled: item.disabled,
                    onClick: () => {
                      if (!item.disabled) {
                        props.menu?.onClick?.({ key: item.key });
                      }
                    },
                  },
                  item.label,
                ),
              ),
            ),
          ]);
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
      props: ['placeholder', 'value'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            class: 'input',
            onInput: (event: any) => emit('update:value', event.target.value),
            placeholder: props.placeholder,
            value: props.value ?? '',
          });
      },
    },
    Modal: {
      name: 'Modal',
      props: ['open', 'title'],
      emits: ['update:open'],
      confirm: state.modalConfirm,
      setup(props: any, { slots }: any) {
        return () =>
          props.open
            ? h('div', { class: 'modal' }, [
                h('div', { class: 'modal-title' }, props.title),
                slots.default?.(),
              ])
            : null;
      },
    },
    Select: {
      name: 'Select',
      props: ['allowClear', 'mode', 'options', 'placeholder', 'value'],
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
            },
            (props.options ?? []).map((option: any) =>
              h('option', { value: option.value }, option.label),
            ),
          );
      },
    },
    Spin: passthrough('Spin', ['spinning']),
    TabPane: {
      name: 'TabPane',
      props: ['key', 'tab'],
      setup(_: unknown, { slots }: any) {
        return () => h('div', { class: 'tabpane' }, slots.default?.());
      },
    },
    Tabs: {
      name: 'Tabs',
      props: ['activeKey'],
      emits: ['change', 'update:activeKey'],
      setup(props: any, { emit, slots }: any) {
        return () => {
          const panes = slots.default?.() ?? [];
          const paneKey = (pane: any) => pane?.key ?? pane?.props?.key;
          const current = props.activeKey ?? paneKey(panes[0]);
          return h('div', { class: 'tabs' }, [
            h(
              'div',
              { class: 'tab-titles' },
              panes.map((pane: any) =>
                h(
                  'button',
                  {
                    class: 'tab-title',
                    onClick: () => {
                      emit('update:activeKey', paneKey(pane));
                      emit('change', paneKey(pane));
                    },
                  },
                  pane.props?.tab,
                ),
              ),
            ),
            h(
              'div',
              { class: 'tabpanel', key: current },
              panes
                .filter((pane: any) => paneKey(pane) === current)
                .map(resolvePaneContent),
            ),
          ]);
        };
      },
    },
    Table: {
      name: 'Table',
      props: [
        'columns',
        'dataSource',
        'pagination',
        'rowKey',
        'rowSelection',
        'scroll',
      ],
      setup(props: any, { slots }: any) {
        const selectAll = () =>
          props.rowSelection?.onChange(
            (props.dataSource ?? []).map((record: any) => String(record.id)),
          );
        return () =>
          h('div', { class: 'table' }, [
            props.rowSelection
              ? h('button', { class: 'select-all', onClick: selectAll }, '全选')
              : null,
            ...(props.dataSource ?? []).flatMap((record: any) =>
              (props.columns ?? []).map((column: any) =>
                slots.bodyCell?.({ column, record }),
              ),
            ),
            slots.emptyText?.(),
          ]);
      },
    },
    Tag: {
      name: 'Tag',
      props: ['color'],
      emits: ['click'],
      setup(_: unknown, { emit, slots }: any) {
        return () =>
          h(
            'span',
            { class: 'tag', onClick: () => emit('click') },
            slots.default?.(),
          );
      },
    },
    Tooltip: passthrough('Tooltip', ['title']),
    Checkbox: passthrough('Checkbox', ['checked']),
    message: state.message,
  };
});

function makeRow(overrides: Record<string, unknown> = {}) {
  return {
    canRemove: true,
    canReprocess: true,
    chunkCount: 3,
    code: 'KBDOC-001',
    fileName: '制度.pdf',
    id: '1',
    indexProgress: 0,
    indexStage: 5,
    knowledgeId: '10',
    knowledgeName: '制度库',
    lastError: null,
    ocrMode: 'Enhanced',
    status: 'Ready',
    unreadablePages: null,
    updateTime: '2026-12-10 10:00:00',
    vectorSyncStatus: 'Synced',
    vectorSyncError: null,
    ...overrides,
  };
}

function makeDeadLetter(overrides: Record<string, unknown> = {}) {
  return {
    id: '9',
    knowledgeId: '10',
    knowledgeName: '制度库',
    documentId: '1',
    fileName: '制度.pdf',
    provider: 'milvus',
    failureCount: 5,
    lastError: '连接超时',
    deadLetteredAt: '2026-12-10 09:00:00',
    canReset: true,
    ...overrides,
  };
}

async function confirmLastModal() {
  const options = state.modalConfirm.mock.calls.at(-1)?.[0];
  expect(options).toBeDefined();
  await options.onOk();
}

function makeStatus(overrides: Record<string, unknown> = {}) {
  return {
    provider: 'BuiltIn',
    healthy: true,
    collectionPrefix: 'mudadmin_ai',
    builtInMaxChunks: 5000,
    builtInMaxDocumentChunks: 120,
    builtInRiskLevel: 0.024,
    engineAvailable: true,
    engineUnavailableReason: null,
    visionEnabled: false,
    pdfOcrMaxPages: 50,
    pdfOcrBudgetSeconds: 60,
    visionMaxPages: 50,
    visionBudgetSeconds: 120,
    maxDocumentBytes: 20 * 1024 * 1024,
    maxDocumentChars: 1000000,
    chunkingStrategy: 'Recursive',
    chunkTargetChars: 500,
    chunkTargetTokens: 400,
    enhanceConcurrency: 4,
    vectorSyncMaxRetries: 3,
    retrievalTimeoutSeconds: 10,
    restartRequired: true,
    ...overrides,
  };
}

/** 收集挂载实例，统一在 afterEach 卸载：未清理的页面会残留 document 全局监听，互相干扰 */
const mountedPages: ReturnType<typeof mount>[] = [];

function mountPage() {
  const wrapper = mount(DocumentsPage);
  mountedPages.push(wrapper);
  return wrapper;
}

afterEach(() => {
  while (mountedPages.length > 0) {
    mountedPages.pop()?.unmount();
  }
});

beforeEach(() => {
  vi.clearAllMocks();
  state.accessCodes = [
    'ai:knowledge:document:reprocess',
    'ai:knowledge:document:remove',
  ];
  api.aiKnowledgeOpsDocuments.mockResolvedValue({
    rows: [makeRow()],
    total: 1,
  });
  api.aiKnowledgeOpsSummary.mockResolvedValue({
    cancelled: 0,
    deadLettered: 0,
    failed: 0,
    pending: 0,
    processing: 0,
    ready: 1,
    total: 1,
    vectorFailed: 0,
    vectorPending: 0,
    vectorSyncing: 0,
    vectorSynced: 1,
  });
  api.aiKnowledgeOpsStatus.mockResolvedValue(makeStatus());
  api.aiKnowledgeOpsVectorDeletes.mockResolvedValue({
    rows: [makeDeadLetter()],
    total: 1,
  });
  api.aiKnowledgeCrossBatchReprocess.mockResolvedValue({
    failures: [],
    succeeded: 1,
  });
  api.aiKnowledgeCrossBatchRemove.mockResolvedValue({
    failures: [],
    succeeded: 1,
  });
  api.aiKnowledgePreviewTargets.mockResolvedValue([
    {
      code: 'KB001',
      enabled: true,
      embeddingModelUnavailable: false,
      id: '10',
      metadataSchemaJson: null,
      name: '制度库',
      readyCount: 1,
      rerankModelKey: null,
    },
  ]);
});

describe('跨库文档与索引页', () => {
  it('加载顶部计数与文档行', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(api.aiKnowledgeOpsSummary).toHaveBeenCalledTimes(1);
    expect(api.aiKnowledgeOpsDocuments).toHaveBeenCalledWith(
      expect.objectContaining({ pageNum: 1, pageSize: 20 }),
    );
    expect(wrapper.text()).toContain('共 1 篇');
    expect(wrapper.text()).toContain('制度库');
    expect(wrapper.text()).toContain('KBDOC-001');
  });

  it('状态条把两套状态聚合为总数与四个chip，异常项高亮', async () => {
    api.aiKnowledgeOpsSummary.mockResolvedValue({
      cancelled: 0,
      deadLettered: 1,
      failed: 2,
      pending: 3,
      processing: 1,
      ready: 4,
      total: 11,
      vectorFailed: 1,
      vectorPending: 2,
      vectorSyncing: 1,
      vectorSynced: 4,
    });
    const wrapper = mountPage();
    await flushPromises();

    const status = wrapper.find('.summary-status');
    expect(status.text()).toContain('共 11 篇');
    // 进行中 = 待处理 + 处理中；同步中 = 向量待同步 + 向量同步中。
    expect(status.text()).toContain('进行中 4');
    expect(status.text()).toContain('同步中 3');
    // 失败 = 文档失败 + 向量失败。
    expect(status.text()).toContain('失败 3');
    expect(status.text()).toContain('死信 1');
  });

  it('点击失败 chip 直接勾选仅看失败并刷新队列', async () => {
    api.aiKnowledgeOpsSummary.mockResolvedValue({
      cancelled: 0,
      deadLettered: 0,
      failed: 2,
      pending: 0,
      processing: 0,
      ready: 1,
      total: 3,
      vectorFailed: 1,
      vectorPending: 0,
      vectorSyncing: 0,
      vectorSynced: 1,
    });
    const wrapper = mountPage();
    await flushPromises();

    const chip = wrapper
      .find('.summary-status')
      .findAll('.tag')
      .find((node) => node.text().includes('失败'));
    await chip?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeOpsDocuments).toHaveBeenLastCalledWith(
      expect.objectContaining({ onlyFailed: true }),
    );
  });

  it('点击死信 chip 切换到死信 Tab 并拉取列表', async () => {
    api.aiKnowledgeOpsSummary.mockResolvedValue({
      cancelled: 0,
      deadLettered: 1,
      failed: 0,
      pending: 0,
      processing: 0,
      ready: 1,
      total: 2,
      vectorFailed: 0,
      vectorPending: 0,
      vectorSyncing: 0,
      vectorSynced: 1,
    });
    const wrapper = mountPage();
    await flushPromises();

    const chip = wrapper
      .find('.summary-status')
      .findAll('.tag')
      .find((node) => node.text().includes('死信'));
    await chip?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeOpsVectorDeletes).toHaveBeenCalledWith(
      expect.objectContaining({ pageNum: 1, pageSize: 20 }),
    );
  });

  it('无编辑/删除权限时按钮置灰', async () => {
    api.aiKnowledgeOpsDocuments.mockResolvedValue({
      rows: [makeRow({ canReprocess: false, canRemove: false })],
      total: 1,
    });
    const wrapper = mountPage();
    await flushPromises();

    // 行操作已收进「更多」下拉，这里只在当前表格的菜单项里校验禁用态。
    const items = wrapper.findAll('.table .dropdown-item');
    const cancel = items.find((node) => node.text().includes('取消索引'));
    const remove = items.find((node) => node.text().includes('删除'));
    expect(cancel?.attributes('disabled')).toBeDefined();
    expect(remove?.attributes('disabled')).toBeDefined();
  });

  it('缺少操作权限码时按钮置灰且死信 Tab 不出现', async () => {
    state.accessCodes = [];
    const wrapper = mountPage();
    await flushPromises();

    const items = wrapper.findAll('.table .dropdown-item');
    expect(
      items
        .find((node) => node.text().includes('取消索引'))
        ?.attributes('disabled'),
    ).toBeDefined();
    expect(
      items
        .find((node) => node.text().includes('删除'))
        ?.attributes('disabled'),
    ).toBeDefined();
    expect(
      wrapper
        .findAll('.tab-title')
        .some((node) => node.text().includes('死信')),
    ).toBe(false);

    await wrapper.find('.select-all').trigger('click');
    const submit = wrapper
      .findAll('button')
      .find((node) => node.text().includes('批量重跑'));
    await submit?.trigger('click');
    await flushPromises();

    expect(state.modalConfirm).not.toHaveBeenCalled();
    expect(api.aiKnowledgeCrossBatchReprocess).not.toHaveBeenCalled();
  });

  it('重跑菜单覆盖库默认与三个档位', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const menu = wrapper.find('.dropdown-menu').text();
    expect(menu).toContain('重新索引');
    expect(menu).toContain('按基础档位重跑');
    expect(menu).toContain('按增强档位重跑');
    expect(menu).toContain('按视觉档位重跑');
  });

  it('打开工作台跳转到对应库的隐藏路由', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const open = wrapper
      .findAll('button')
      .find((node) => node.text().includes('打开工作台'));
    await open?.trigger('click');

    expect(state.push).toHaveBeenCalledWith({
      path: '/ai-knowledge/workspace',
      query: { knowledgeId: '10' },
    });
  });

  it('处理中的文档展示进度提示且可取消', async () => {
    api.aiKnowledgeOpsDocuments.mockResolvedValue({
      rows: [
        makeRow({
          indexProgress: 40,
          status: 'Processing',
          vectorSyncStatus: 'Pending',
        }),
      ],
      total: 1,
    });
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.text()).toContain('索引进度 40%');
    const cancel = wrapper
      .findAll('.table .dropdown-item')
      .find((node) => node.text().includes('取消索引'));
    expect(cancel?.attributes('disabled')).toBeUndefined();
  });

  it('勾选文档后跨库批量重跑，失败明细进结果弹窗', async () => {
    api.aiKnowledgeCrossBatchReprocess.mockResolvedValue({
      failures: [{ documentId: '2', reason: '文档正在索引中' }],
      succeeded: 1,
    });
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('.select-all').trigger('click');
    const submit = wrapper
      .findAll('button')
      .find((node) => node.text().includes('批量重跑'));
    await submit?.trigger('click');
    await confirmLastModal();
    await flushPromises();

    expect(api.aiKnowledgeCrossBatchReprocess).toHaveBeenCalledWith(
      ['1'],
      undefined,
    );
    expect(wrapper.text()).toContain('成功 1 篇');
    expect(wrapper.text()).toContain('文档正在索引中');
  });

  it('勾选文档后跨库批量删除，失败明细进结果弹窗并刷新计数', async () => {
    api.aiKnowledgeCrossBatchRemove.mockResolvedValue({
      failures: [{ documentId: '2', reason: '文档正在索引中' }],
      succeeded: 1,
    });
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('.select-all').trigger('click');
    const submit = wrapper
      .findAll('button')
      .find((node) => node.text().includes('批量删除'));
    await submit?.trigger('click');
    await confirmLastModal();
    await flushPromises();

    expect(api.aiKnowledgeCrossBatchRemove).toHaveBeenCalledWith(['1']);
    expect(wrapper.text()).toContain('成功 1 篇');
    expect(wrapper.text()).toContain('文档正在索引中');
    // 删除后队列与顶部计数均刷新。
    expect(api.aiKnowledgeOpsDocuments).toHaveBeenCalledTimes(2);
    expect(api.aiKnowledgeOpsSummary).toHaveBeenCalledTimes(2);
  });

  it('未勾选时批量删除按钮置灰且不发起请求', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const submit = wrapper
      .findAll('button')
      .find((node) => node.text().includes('批量删除'));
    expect(submit?.attributes('disabled')).toBeDefined();
    await submit?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeCrossBatchRemove).not.toHaveBeenCalled();
  });

  it('引擎不可用时展示置顶告警，展开后显示启动期口径', async () => {
    api.aiKnowledgeOpsStatus.mockResolvedValue(
      makeStatus({
        engineAvailable: false,
        engineUnavailableReason: '模型文件缺失',
      }),
    );
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.text()).toContain('扫描件将无法识别');

    const toggle = wrapper
      .findAll('button')
      .find((node) => node.text().includes('运行期诊断'));
    await toggle?.trigger('click');
    expect(wrapper.text()).toContain('提供程序');
    expect(wrapper.text()).toContain('模型文件缺失');
  });

  it('切换到死信 Tab 拉取列表，重置复用单库端点', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const deadTab = wrapper
      .findAll('.tab-title')
      .find((node) => node.text().includes('死信'));
    await deadTab?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeOpsVectorDeletes).toHaveBeenCalledWith(
      expect.objectContaining({ pageNum: 1, pageSize: 20 }),
    );
    expect(wrapper.text()).toContain('milvus');

    const reset = wrapper
      .findAll('.table button')
      .find((node) => node.text().includes('重置'));
    await reset?.trigger('click');
    await confirmLastModal();
    await flushPromises();

    expect(api.aiKnowledgeResetVectorDelete).toHaveBeenCalledWith('10', '9');
  });

  it('展示 OCR 失败分类标签，并按分类筛选', async () => {
    api.aiKnowledgeOpsDocuments.mockResolvedValue({
      rows: [makeRow({ ocrFailureKind: 'NoTextFound' })],
      total: 1,
    });
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.text()).toContain('未识别到文本');

    const searchForm = wrapper.findComponent({ name: 'SearchForm' });
    searchForm.vm.$emit('submit', { ocrFailureKind: 'NoTextFound' });
    await flushPromises();

    expect(api.aiKnowledgeOpsDocuments).toHaveBeenLastCalledWith(
      expect.objectContaining({ ocrFailureKind: 'NoTextFound' }),
    );
  });

  it('批量删除只提交具备删除能力位的行', async () => {
    api.aiKnowledgeOpsDocuments.mockResolvedValue({
      rows: [makeRow(), makeRow({ id: '2', canRemove: false })],
      total: 2,
    });
    api.aiKnowledgeCrossBatchRemove.mockResolvedValue({
      failures: [],
      succeeded: 1,
    });
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('.select-all').trigger('click');
    const submit = wrapper
      .findAll('button')
      .find((node) => node.text().includes('批量删除'));
    await submit?.trigger('click');
    await confirmLastModal();
    await flushPromises();

    expect(api.aiKnowledgeCrossBatchRemove).toHaveBeenCalledWith(['1']);
  });
});

describe('队列轮询与标签页可见性', () => {
  beforeEach(() => {
    // 只伪造成轮询用的 interval：保留真实 setTimeout，避免测试工具自身的异步冲刷被冻结
    vi.useFakeTimers({ toFake: ['clearInterval', 'setInterval'] });
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('存在处理中任务时每 5s 轮询，全部就绪后停止', async () => {
    let round = 0;
    api.aiKnowledgeOpsDocuments.mockImplementation(async () => {
      round += 1;
      return {
        rows: [makeRow({ status: round < 3 ? 'Processing' : 'Ready' })],
        total: 1,
      };
    });
    mountPage();
    await flushPromises();
    const afterMount = api.aiKnowledgeOpsDocuments.mock.calls.length;

    await vi.advanceTimersByTimeAsync(5_000);
    expect(api.aiKnowledgeOpsDocuments.mock.calls.length).toBe(afterMount + 1);

    // 第二次轮询拿到 Ready 行，轮询停止：后续时间片不再产生请求
    await vi.advanceTimersByTimeAsync(5_000);
    expect(api.aiKnowledgeOpsDocuments.mock.calls.length).toBe(afterMount + 2);
    await vi.advanceTimersByTimeAsync(20_000);
    expect(api.aiKnowledgeOpsDocuments.mock.calls.length).toBe(afterMount + 2);
  });

  it('标签页隐藏时不刷新，重新可见立即补一次', async () => {
    mountPage();
    await flushPromises();
    const before = api.aiKnowledgeOpsDocuments.mock.calls.length;

    Object.defineProperty(document, 'visibilityState', {
      configurable: true,
      value: 'hidden',
    });
    document.dispatchEvent(new Event('visibilitychange'));
    await flushPromises();
    expect(api.aiKnowledgeOpsDocuments.mock.calls.length).toBe(before);

    Object.defineProperty(document, 'visibilityState', {
      configurable: true,
      value: 'visible',
    });
    document.dispatchEvent(new Event('visibilitychange'));
    await flushPromises();
    expect(api.aiKnowledgeOpsDocuments.mock.calls.length).toBe(before + 1);

    Object.defineProperty(document, 'visibilityState', {
      configurable: true,
      value: 'visible',
    });
  });
});
