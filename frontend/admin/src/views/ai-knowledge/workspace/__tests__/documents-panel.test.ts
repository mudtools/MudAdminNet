import { flushPromises, mount } from '@vue/test-utils';

import { Modal } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentsPanel from '../documents-panel.vue';

const state = vi.hoisted(() => ({
  /** 与真实 useAccess 一致：任一权限码命中即通过（ANY 语义） */
  allowed: new Set<string>(),
  rows: [] as any[],
  picker: null as any,
  reload: vi.fn(),
  uploadModal: null as any,
  uploadTasks: [] as any[],
  chunks: null as any,
}));

const api = vi.hoisted(() => ({
  aiKnowledgeBatchRemove: vi.fn(),
  aiKnowledgeBatchReprocess: vi.fn(),
  aiKnowledgeCancelIndex: vi.fn(),
  aiKnowledgeDocuments: vi.fn(),
  aiKnowledgeDownload: vi.fn(),
  aiKnowledgeLimits: vi.fn(),
  aiKnowledgeRemoveDocument: vi.fn(),
  aiKnowledgeReprocess: vi.fn(),
  aiKnowledgeUpload: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('@/components/access', () => ({
  useAccess: () => ({
    // 真实实现是「任一命中」（hasAccessByCodes 取交集长度 > 0），此处不得用 every
    hasAccessByCodes: (codes: string[]) =>
      codes.some((code) => state.allowed.has(code)),
  }),
}));

vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: vi.fn(async () => ({})),
  useTableQuery: () => ({ query: vi.fn(), reload: state.reload }),
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('@/stores', () => ({
  useAiKnowledgeUploadStore: () => ({
    clear: vi.fn(),
    enqueue: vi.fn(),
    onSettled: vi.fn(() => () => {}),
    retry: vi.fn(),
    tasksOf: () => state.uploadTasks,
  }),
}));

vi.mock('@/utils/download', () => ({ downloadFileFromBlob: vi.fn() }));

// 字典链路依赖运行时网络，面板测试只关心编排与提交参数，用带值回退的空替身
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
    getDictOptions: () => [],
    isDictLoading: () => false,
  };
});

vi.mock('@mud/foundation', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@mud/foundation')>()),
  formatDateTime: (value: string) => value,
}));

vi.mock('@mud/ui/locales', () => ({
  useMudI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('@antdv-next/icons', () => {
  const icon = { name: 'Icon', setup: () => () => null };
  return {
    ClearOutlined: icon,
    DeleteOutlined: icon,
    DownloadOutlined: icon,
    EyeOutlined: icon,
    MoreOutlined: icon,
    ProfileOutlined: icon,
    PlusOutlined: icon,
    RedoOutlined: icon,
    StopOutlined: icon,
    SyncOutlined: icon,
    ThunderboltOutlined: icon,
    UploadOutlined: icon,
  };
});

vi.mock('../../components/knowledge-chunks-drawer.vue', () => ({
  default: {
    name: 'KnowledgeChunksDrawer',
    props: [
      'open',
      'documentId',
      'fileName',
      'knowledgeId',
      'canViewOriginal',
      'canDownloadOriginal',
    ],
    setup(props: any) {
      state.chunks = props;
      return () => null;
    },
  },
}));

vi.mock('../documents-search.vue', () => ({
  default: {
    name: 'DocumentsSearchForm',
    setup(_: unknown, { slots }: any) {
      return () => slots.toolbar?.();
    },
  },
}));

vi.mock('../document-picker-modal.vue', () => ({
  default: {
    name: 'DocumentPickerModal',
    props: ['open', 'knowledgeId'],
    setup(props: any) {
      state.picker = props;
      return () => null;
    },
  },
}));

vi.mock('../document-upload-modal.vue', () => ({
  default: {
    name: 'DocumentUploadModal',
    props: [
      'open',
      'knowledgeId',
      'knowledgeName',
      'defaultOcrMode',
      'disabled',
    ],
    setup(props: any) {
      state.uploadModal = props;
      return () => null;
    },
  },
}));

vi.mock('vxe-table', async () => {
  const { h } = await import('vue');
  return {
    VxeGrid: {
      name: 'VxeGrid',
      props: ['columns'],
      setup(props: any, { slots, expose }: any) {
        expose({
          getCheckboxRecords: () => [],
          getTableData: () => ({ tableData: state.rows }),
        });
        return () =>
          h('div', { class: 'grid' }, [
            slots['toolbar-left']?.(),
            ...state.rows.map((row) =>
              h(
                'div',
                { class: 'grid-row' },
                (props.columns ?? [])
                  .filter((column: any) => column.slots?.default)
                  .map((column: any) =>
                    h(
                      'div',
                      { 'data-col': String(column.field ?? column.title) },
                      (slots as any)[column.slots.default]?.({ row }),
                    ),
                  ),
              ),
            ),
            slots.empty?.(),
          ]);
      },
    },
  };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string) => ({
    name,
    setup(_: unknown, { slots }: any) {
      return () => h('div', { class: name.toLowerCase() }, slots.default?.());
    },
  });
  return {
    Alert: passthrough('Alert'),
    Button: {
      name: 'Button',
      props: ['disabled', 'loading', 'size', 'type', 'icon'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              class: 'btn',
              disabled: props.disabled,
              onClick: () => emit('click'),
            },
            slots.default?.(),
          );
      },
    },
    message: { error: vi.fn(), success: vi.fn() },
    Modal: { name: 'Modal', confirm: vi.fn(), setup: () => () => null },
    /** 解析档位下拉：平铺渲染选项文本，便于断言默认档位 */
    Select: {
      name: 'Select',
      props: ['value', 'options', 'disabled'],
      setup(props: any) {
        return () =>
          h(
            'span',
            { class: 'select', 'data-value': props.value },
            ((props.options ?? []) as any[]).map((option: any) =>
              h('span', { class: 'select-option' }, option.label),
            ),
          );
      },
    },
    /** 下拉菜单项直接平铺渲染，便于按文案断言与点击（真实组件需先点「更多」） */
    Dropdown: {
      name: 'Dropdown',
      props: ['menu', 'trigger'],
      setup(props: any, { slots }: any) {
        return () =>
          h('span', { class: 'dropdown' }, [
            slots.default?.(),
            ...((props.menu?.items ?? []) as any[]).map((item: any) =>
              h(
                'button',
                {
                  class: 'dropdown-item',
                  onClick: () => props.menu?.onClick?.({ key: item.key }),
                },
                item.label,
              ),
            ),
          ]);
      },
    },
    Space: passthrough('Space'),
    Progress: {
      name: 'Progress',
      props: ['percent', 'showInfo'],
      setup(props: any) {
        return () =>
          h('div', {
            class: 'progress',
            'data-percent': String(props.percent),
          });
      },
    },
    Tag: {
      name: 'Tag',
      setup(_: unknown, { slots }: any) {
        return () => h('span', { class: 'tag' }, slots.default?.());
      },
    },
    Tooltip: {
      name: 'Tooltip',
      props: ['title'],
      setup(props: any, { slots }: any) {
        return () =>
          h('span', { 'data-tip': props.title ?? '' }, slots.default?.());
      },
    },
    Upload: {
      name: 'Upload',
      props: ['disabled'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'span',
            { class: 'upload', 'data-disabled': props.disabled },
            slots.default?.(),
          );
      },
    },
  };
});

function workspace(overrides: Record<string, unknown> = {}) {
  return {
    canEditDocuments: true,
    canManage: true,
    canQuery: true,
    canRead: true,
    chunkingPreset: null,
    defaultOcrMode: 'Enhanced',
    documentCount: 1,
    embeddingDimension: 1024,
    embeddingModelKey: 'embedding',
    failedDocumentCount: 0,
    id: '77',
    name: '制度库',
    indexingDocuments: [],
    readyDocumentCount: 1,
    rerankModelKey: null,
    status: '0',
    syncingDocumentCount: 0,
    version: 1,
    ...overrides,
  } as any;
}

function documentRow(overrides: Record<string, unknown> = {}) {
  return {
    attempts: 0,
    cancelRequested: false,
    chunkCount: 3,
    content: '',
    contentType: 'text/plain',
    createTime: '2026-12-01T00:00:00Z',
    fileName: '制度.pdf',
    fileSize: 2048,
    id: '1',
    indexGeneration: 1,
    indexProgress: 0,
    indexStage: 0,
    indexedAt: '2026-12-01T00:00:00Z',
    knowledgeId: '77',
    lastError: null,
    sourceDocumentId: null,
    status: 'Ready',
    vectorSyncError: null,
    vectorSyncStatus: 'Synced',
    version: 1,
    ...overrides,
  };
}

async function mountPanel(knowledge = workspace()) {
  const wrapper = mount(DocumentsPanel, {
    // 模板使用 $t（真实 zh-CN 语言包），这里只需补一个 no-op 指令
    global: { directives: { access: {} } },
    props: { knowledge, knowledgeId: '77', refreshToken: 0 },
  });
  await flushPromises();
  return wrapper;
}

/** 按可见文案定位按钮（模板 $t 走真实中文语言包） */
function buttonByText(wrapper: ReturnType<typeof mount>, text: string) {
  return wrapper
    .findAll('button.btn')
    .find((button) => button.text().trim() === text);
}

beforeEach(() => {
  vi.clearAllMocks();
  state.rows = [];
  state.picker = null;
  state.uploadModal = null;
  state.uploadTasks = [];
  state.chunks = null;
  state.allowed = new Set([
    'ai:knowledge:document:reprocess',
    'ai:knowledge:document:upload',
    'ai:knowledge:read',
    'document:document:edit',
    'document:list',
  ]);
  api.aiKnowledgeLimits.mockResolvedValue({
    allowedExtensions: ['.pdf'],
    maxDocumentBytes: 1024 * 1024,
  });
  api.aiKnowledgeDocuments.mockResolvedValue({ rows: [], total: 0 });
});

describe('知识库文档面板入口与来源', () => {
  it('三项权限与库启用同时满足时「从文档中心添加」可点', async () => {
    const wrapper = await mountPanel();

    const importButton = buttonByText(wrapper, '从文档中心添加');
    expect(importButton).toBeDefined();
    expect(importButton?.attributes('disabled')).toBeUndefined();

    await importButton?.trigger('click');
    expect(state.picker?.open).toBe(true);
    expect(state.picker?.knowledgeId).toBe('77');
  });

  it('缺少 document:document:edit 时按钮禁用（权限码按「全部满足」判定）', async () => {
    state.allowed = new Set([
      'ai:knowledge:document:upload',
      'ai:knowledge:read',
      'document:list',
    ]);
    const wrapper = await mountPanel();

    const importButton = buttonByText(wrapper, '从文档中心添加');
    expect(importButton?.attributes('disabled')).toBeDefined();
    // 禁用原因提示缺文档中心权限，而不是等到提交才 403
    expect(wrapper.html()).toContain('pages.ai.knowledge.importNoPermission');

    state.picker = null;
    await importButton?.trigger('click');
    expect(state.picker).toBeNull();
  });

  it('缺少 document:list 时按钮同样禁用（选择器读不到文档列表）', async () => {
    state.allowed = new Set([
      'ai:knowledge:document:upload',
      'ai:knowledge:read',
      'document:document:edit',
    ]);
    const wrapper = await mountPanel();

    expect(
      buttonByText(wrapper, '从文档中心添加')?.attributes('disabled'),
    ).toBeDefined();
  });

  it('缺少 ai:knowledge:document:upload 时按钮禁用', async () => {
    state.allowed = new Set([
      'ai:knowledge:read',
      'document:document:edit',
      'document:list',
    ]);
    const wrapper = await mountPanel();

    expect(
      buttonByText(wrapper, '从文档中心添加')?.attributes('disabled'),
    ).toBeDefined();
  });

  it('上传按钮打开上传弹窗并透传库信息与默认档位', async () => {
    const wrapper = await mountPanel();

    const uploadButton = buttonByText(wrapper, '上传文档');
    expect(uploadButton).toBeDefined();
    await uploadButton?.trigger('click');

    expect(state.uploadModal?.open).toBe(true);
    expect(state.uploadModal?.knowledgeId).toBe('77');
    expect(state.uploadModal?.knowledgeName).toBe('制度库');
    expect(state.uploadModal?.defaultOcrMode).toBe('Enhanced');
  });

  it('存在排队或上传中任务时按钮展示后台进度且仍可打开弹窗', async () => {
    state.uploadTasks = [
      { status: 'uploading' },
      { status: 'queued' },
      { status: 'success' },
    ];
    const wrapper = await mountPanel();

    const activeButton = buttonByText(wrapper, '上传中（2）');
    expect(activeButton).toBeDefined();
    expect(activeButton?.attributes('disabled')).toBeUndefined();

    await activeButton?.trigger('click');
    expect(state.uploadModal?.open).toBe(true);
  });

  it('知识库停用时上传与导入均禁用并给出停用原因', async () => {
    const wrapper = await mountPanel(workspace({ status: '1' }));

    expect(
      buttonByText(wrapper, '从文档中心添加')?.attributes('disabled'),
    ).toBeDefined();
    const uploadButton = buttonByText(wrapper, '上传文档');
    expect(uploadButton?.attributes('disabled')).toBeDefined();
    // 禁用原因由 useI18n 的 t() 产出（测试中 mock 为返回 key）；按内容定位
    const tips = wrapper
      .findAll('[data-tip]')
      .map((node) => node.attributes('data-tip'));
    expect(tips).toContain('pages.ai.knowledge.knowledgeDisabledTip');
  });

  it('空态提供「从文档中心添加」的第二个动作', async () => {
    const wrapper = await mountPanel();

    expect(wrapper.text()).toContain('或从文档中心添加已有文档');
  });

  it('来源列区分直传与文档中心，下载按钮按能力位显隐', async () => {
    state.rows = [
      // 直传文档：后端恒下发能力位 true
      documentRow({
        canDownloadOriginal: true,
        id: '1',
        sourceDocumentId: null,
      }),
      documentRow({
        canDownloadOriginal: true,
        id: '2',
        sourceDocumentId: '9007199254740993',
      }),
      documentRow({
        canDownloadOriginal: false,
        id: '3',
        sourceDocumentId: '5',
      }),
      // 能力位缺省按 fail-closed 处理，不暴露下载入口
      documentRow({ id: '4', sourceDocumentId: null }),
    ];
    const wrapper = await mountPanel();

    const sourceCells = wrapper.findAll('[data-col="sourceDocumentId"]');
    expect(sourceCells).toHaveLength(4);
    expect(sourceCells[0]?.text()).toContain('直传');
    expect(sourceCells[1]?.text()).toContain('文档中心');
    expect(sourceCells[1]?.find('[data-tip]').attributes('data-tip')).toBe(
      '来源文档编号：9007199254740993',
    );

    const downloadItems = wrapper
      .findAll('[data-col="action"]')
      .map((cell) =>
        cell
          .findAll('.dropdown-item')
          .some((item) => item.text().trim() === 'pages.common.download'),
      );
    expect(downloadItems[0]).toBe(true);
    // 导入文档：能力位为 true 才出现下载入口
    expect(downloadItems[1]).toBe(true);
    // 能力位为 false 的导入文档不出现下载入口
    expect(downloadItems[2]).toBe(false);
    // 能力位缺省同样不出现（fail-closed）
    expect(downloadItems[3]).toBe(false);
  });

  it('OCR 文档展示识别页数徽标与不可读页提示，无 OCR 不显示', async () => {
    state.rows = [
      documentRow({
        id: '1',
        ocrApplied: true,
        ocrPages: '2,5',
        unreadablePages: '3,7',
      }),
      documentRow({ id: '2' }),
    ];
    const wrapper = await mountPanel();

    const fileCells = wrapper.findAll('[data-col="fileName"]');
    expect(fileCells[0]?.text()).toContain('OCR ×2');
    expect(fileCells[0]?.text()).toContain('未读出 ×2');
    const tips = fileCells[0]
      ?.findAll('[data-tip]')
      .map((node) => node.attributes('data-tip'));
    expect(tips).toContain('机器识别页：第 2、5 页');
    expect(tips?.some((tip) => tip?.includes('第 3、7 页'))).toBe(true);

    // 无 OCR 参与的文档行为与现状一致：不出现任何识别徽标
    expect(fileCells[1]?.text()).not.toContain('OCR ×');
    expect(fileCells[1]?.text()).not.toContain('未读出');
  });

  it('校对状态徽章区分更新中/已生效/草稿/失败并悬浮展示失败原因', async () => {
    state.rows = [
      documentRow({
        hasActiveProofread: true,
        id: '1',
        proofreadStatus: 'draft',
        proofreadSyncStatus: 'pending',
      }),
      documentRow({
        id: '2',
        proofreadStatus: 'active',
        proofreadSyncStatus: 'idle',
      }),
      documentRow({
        id: '3',
        proofreadStatus: 'draft',
        proofreadSyncStatus: 'idle',
      }),
      documentRow({
        id: '4',
        proofreadStatus: 'draft',
        proofreadSyncError: '向量同步超时',
        proofreadSyncStatus: 'failed',
      }),
    ];
    const wrapper = await mountPanel();

    const fileCells = wrapper.findAll('[data-col="fileName"]');
    expect(fileCells[0]?.text()).toContain('校对更新中');
    expect(fileCells[1]?.text()).toContain('人工校对已生效');
    expect(fileCells[2]?.text()).toContain('草稿未发布');
    expect(fileCells[3]?.text()).toContain('校对更新失败');
    const failedTips = fileCells[3]
      ?.findAll('[data-tip]')
      .map((node) => node.attributes('data-tip'));
    expect(failedTips).toContain('向量同步超时');
  });

  it('按增强档位重跑收进「更多」下拉，二次确认后按 Enhanced 提交', async () => {
    state.rows = [documentRow()];
    api.aiKnowledgeReprocess.mockResolvedValue(undefined);
    const wrapper = await mountPanel();

    const enhanced = wrapper
      .find('[data-col="action"]')
      .findAll('.dropdown-item')
      .find(
        (item) =>
          item.text().trim() === 'pages.ai.knowledge.enhancedReprocessAction',
      );
    expect(enhanced).toBeDefined();
    await enhanced?.trigger('click');

    // 收进下拉不等于省掉确认：仍以 Modal 二次确认，确认后才提交
    const confirm = vi.mocked(Modal.confirm).mock.calls.at(-1)?.[0] as any;
    expect(confirm?.title).toBe('pages.ai.knowledge.enhancedReprocessConfirm');
    await confirm.onOk();
    await flushPromises();

    expect(api.aiKnowledgeReprocess).toHaveBeenCalledWith(
      '77',
      '1',
      'Enhanced',
      true,
    );
    expect(wrapper.emitted('changed')).toHaveLength(1);
  });

  it('按视觉档位重跑以 Vision 档位提交', async () => {
    state.rows = [documentRow()];
    api.aiKnowledgeReprocess.mockResolvedValue(undefined);
    const wrapper = await mountPanel();

    const vision = wrapper
      .find('[data-col="action"]')
      .findAll('.dropdown-item')
      .find(
        (item) =>
          item.text().trim() === 'pages.ai.knowledge.visionReprocessAction',
      );
    expect(vision).toBeDefined();
    await vision?.trigger('click');

    const confirm = vi.mocked(Modal.confirm).mock.calls.at(-1)?.[0] as any;
    expect(confirm?.title).toBe('pages.ai.knowledge.visionReprocessConfirm');
    await confirm.onOk();
    await flushPromises();

    expect(api.aiKnowledgeReprocess).toHaveBeenCalledWith(
      '77',
      '1',
      'Vision',
      true,
    );
  });

  it('按基础档位重跑以 Basic 档位提交', async () => {
    state.rows = [documentRow()];
    api.aiKnowledgeReprocess.mockResolvedValue(undefined);
    const wrapper = await mountPanel();

    const basic = wrapper
      .find('[data-col="action"]')
      .findAll('.dropdown-item')
      .find(
        (item) =>
          item.text().trim() === 'pages.ai.knowledge.basicReprocessAction',
      );
    expect(basic).toBeDefined();
    await basic?.trigger('click');

    const confirm = vi.mocked(Modal.confirm).mock.calls.at(-1)?.[0] as any;
    expect(confirm?.title).toBe('pages.ai.knowledge.basicReprocessConfirm');
    await confirm.onOk();
    await flushPromises();

    expect(api.aiKnowledgeReprocess).toHaveBeenCalledWith(
      '77',
      '1',
      'Basic',
      true,
    );
  });

  it('查看文档按行级能力位放开原文入口，源文档不可下载时不放开', async () => {
    state.rows = [documentRow({ canDownloadOriginal: true, id: '1' })];
    const wrapper = await mountPanel();

    const view = wrapper
      .findAll('button.btn')
      .find((button) => button.text().trim() === '查看文档');
    expect(view).toBeDefined();
    await view?.trigger('click');
    expect(state.chunks?.open).toBe(true);
    expect(state.chunks?.documentId).toBe('1');
    expect(state.chunks?.canViewOriginal).toBe(true);
    expect(state.chunks?.canDownloadOriginal).toBe(true);

    state.chunks = null;
    state.rows = [documentRow({ canDownloadOriginal: false, id: '2' })];
    const restrictedWrapper = await mountPanel();
    const restrictedView = restrictedWrapper
      .findAll('button.btn')
      .find((button) => button.text().trim() === '查看文档');
    await restrictedView?.trigger('click');
    expect(state.chunks?.open).toBe(true);
    expect(state.chunks?.canViewOriginal).toBe(false);
    expect(state.chunks?.canDownloadOriginal).toBe(false);
  });

  it('导入完成后回第 1 页并通知父级刷新摘要', async () => {
    state.rows = [documentRow()];
    const wrapper = await mountPanel();

    // 选择器在提交成功后 emit changed；面板据此 reload + emit changed
    const picker = wrapper.findComponent({ name: 'DocumentPickerModal' });
    await picker.vm.$emit('changed');

    expect(state.reload).toHaveBeenCalledTimes(1);
    expect(wrapper.emitted('changed')).toHaveLength(1);
  });

  it('处理中文档展示进度条，取消中隐藏进度并退出取消入口', async () => {
    state.rows = [
      documentRow({
        id: '1',
        indexProgress: 40,
        indexStage: 3,
        status: 'Processing',
        vectorSyncStatus: 'Pending',
      }),
      documentRow({
        cancelRequested: true,
        id: '2',
        indexProgress: 40,
        indexStage: 3,
        status: 'Processing',
        vectorSyncStatus: 'Pending',
      }),
    ];
    const wrapper = await mountPanel();

    const stageCells = wrapper.findAll('[data-col="status"]');
    expect(stageCells[0]?.find('.progress').attributes('data-percent')).toBe(
      '40',
    );
    // 取消中：进度条让位给「取消中」标签（批边界收口前不再显示百分比）
    expect(stageCells[1]?.find('.progress').exists()).toBe(false);
    expect(stageCells[1]?.text()).toContain(
      'pages.ai.knowledge.stageCancelling',
    );

    const cancelItems = wrapper
      .findAll('[data-col="action"]')
      .map((cell) =>
        cell
          .findAll('.dropdown-item')
          .some(
            (item) =>
              item.text().trim() === 'pages.ai.knowledge.cancelIndexAction',
          ),
      );
    expect(cancelItems[0]).toBe(true);
    expect(cancelItems[1]).toBe(false);
  });

  it('待处理文档可从「更多」取消索引，二次确认后提交', async () => {
    state.rows = [documentRow({ id: '1', status: 'Pending' })];
    api.aiKnowledgeCancelIndex.mockResolvedValue(true);
    const wrapper = await mountPanel();

    const cancel = wrapper
      .find('[data-col="action"]')
      .findAll('.dropdown-item')
      .find(
        (item) => item.text().trim() === 'pages.ai.knowledge.cancelIndexAction',
      );
    expect(cancel).toBeDefined();
    await cancel?.trigger('click');

    const confirm = vi.mocked(Modal.confirm).mock.calls.at(-1)?.[0] as any;
    expect(confirm?.title).toBe('pages.ai.knowledge.cancelIndexConfirm');
    await confirm.onOk();
    await flushPromises();

    expect(api.aiKnowledgeCancelIndex).toHaveBeenCalledWith('77', '1');
    expect(wrapper.emitted('changed')).toHaveLength(1);
  });

  it('已取消文档可重新索引', async () => {
    state.rows = [documentRow({ id: '1', status: 'Cancelled' })];
    api.aiKnowledgeReprocess.mockResolvedValue(undefined);
    const wrapper = await mountPanel();

    const reprocess = wrapper
      .find('[data-col="action"]')
      .findAll('.dropdown-item')
      .find(
        (item) => item.text().trim() === 'pages.ai.knowledge.reprocessAction',
      );
    expect(reprocess).toBeDefined();
    await reprocess?.trigger('click');

    const confirm = vi.mocked(Modal.confirm).mock.calls.at(-1)?.[0] as any;
    await confirm.onOk();
    await flushPromises();

    // 未显式选档位即回到库默认（ocrMode 缺省由后端取库级默认）
    expect(api.aiKnowledgeReprocess).toHaveBeenCalledWith(
      '77',
      '1',
      undefined,
      true,
    );
  });

  it('上下文保持响应式：库停用后上传按钮即时禁用', async () => {
    const wrapper = await mountPanel(workspace({ status: '0' }));
    expect(
      buttonByText(wrapper, '上传文档')?.attributes('disabled'),
    ).toBeUndefined();

    await wrapper.setProps({ knowledge: workspace({ status: '1' }) });
    await flushPromises();

    expect(
      buttonByText(wrapper, '上传文档')?.attributes('disabled'),
    ).toBeDefined();
  });
});
