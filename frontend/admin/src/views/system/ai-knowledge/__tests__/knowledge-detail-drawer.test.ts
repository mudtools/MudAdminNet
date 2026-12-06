import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import KnowledgeDetailDrawer from '../knowledge-detail-drawer.vue';

const state = vi.hoisted(() => ({
  allowed: new Set<string>(),
  confirm: vi.fn(),
  message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
}));

const api = vi.hoisted(() => ({
  aiKnowledgeChunks: vi.fn(),
  aiKnowledgeDocuments: vi.fn(),
  aiKnowledgeDownload: vi.fn(),
  aiKnowledgeGrants: vi.fn(),
  aiKnowledgeLimits: vi.fn(),
  aiKnowledgePreview: vi.fn(),
  aiKnowledgeReferences: vi.fn(),
  aiKnowledgeRemoveDocument: vi.fn(),
  aiKnowledgeReprocess: vi.fn(),
  aiKnowledgeUpload: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('@/components/access', () => ({
  useAccess: () => ({
    hasAccessByCodes: (codes: string[]) =>
      codes.every((code) => state.allowed.has(code)),
  }),
}));

vi.mock('@/components/resource-grant', () => ({
  ResourceGrantEditor: {
    name: 'ResourceGrantEditor',
    props: ['config', 'descriptor', 'loading', 'readonly'],
    setup: () => () => null,
  },
}));

vi.mock('@/hooks/use-resource-grant-schema', async () => {
  const { ref } = await import('vue');
  return {
    useResourceGrantSchema: () => ({
      error: ref(''),
      load: vi.fn(),
      schema: ref(null),
    }),
  };
});

vi.mock('@/utils/download', () => ({ downloadFileFromBlob: vi.fn() }));
vi.mock('@/views/ai/assistant/platform', () => ({
  useAdminAiPlatform: () => ({}),
}));
vi.mock('@mud/ai/views', () => ({
  AiDialog: {
    name: 'AiDialog',
    props: [
      'platform',
      'knowledgeBaseId',
      'scopeName',
      'embedded',
      'showSessionSidebar',
    ],
    setup: () => () => null,
  },
}));
vi.mock('@mud/foundation', () => ({
  formatDateTime: (value: unknown) => value ?? '-',
}));

const tKey = vi.hoisted(() => (key: string) => key);
vi.mock('@mud/ui/locales', () => ({ useI18n: () => ({ t: tKey }) }));
vi.mock('vue-router', () => ({ useRouter: () => ({ push: vi.fn() }) }));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => slots.default?.();
    },
  });
  const TextArea = {
    name: 'TextArea',
    props: ['value', 'rows', 'maxlength', 'placeholder'],
    emits: ['update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h('textarea', {
          value: props.value,
          onInput: (event: any) => emit('update:value', event.target.value),
        });
    },
  };
  const Input = Object.assign(
    passthrough('Input', ['value', 'placeholder', 'allowClear']),
    { TextArea },
  );
  return {
    Alert: passthrough('Alert', ['message', 'type', 'showIcon']),
    Button: {
      name: 'Button',
      props: ['size', 'type', 'loading', 'danger', 'icon'],
      emits: ['click'],
      setup(_: unknown, { slots, emit }: any) {
        return () =>
          h('button', { onClick: () => emit('click') }, slots.default?.());
      },
    },
    Drawer: {
      name: 'Drawer',
      props: ['open', 'title', 'size', 'destroyOnClose'],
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
    Input,
    message: state.message,
    Modal: { confirm: state.confirm },
    Popconfirm: passthrough('Popconfirm', ['title', 'disabled']),
    Space: passthrough('Space', ['size']),
    Spin: passthrough('Spin', ['spinning']),
    Switch: passthrough('Switch', ['checked', 'size']),
    Table: passthrough('Table', [
      'columns',
      'dataSource',
      'pagination',
      'rowKey',
      'size',
    ]),
    TabPane: {
      name: 'TabPane',
      props: ['tab'],
      setup(props: any, { slots }: any) {
        return () =>
          h('div', { class: 'tabpane' }, [
            h('span', { class: 'tablabel' }, props.tab),
            slots.default?.(),
          ]);
      },
    },
    Tabs: passthrough('Tabs', ['activeKey']),
    Tag: passthrough('Tag', ['color']),
    Tooltip: passthrough('Tooltip', ['title']),
    Upload: passthrough('Upload', [
      'accept',
      'beforeUpload',
      'customRequest',
      'disabled',
      'showUploadList',
      'multiple',
    ]),
  };
});

function makeKnowledge(overrides: Record<string, unknown> = {}) {
  return {
    id: 'k1',
    name: '产品库',
    status: '0',
    canQuery: true,
    canRead: true,
    canEditDocuments: false,
    canManage: false,
    documentCount: 0,
    readyDocumentCount: 0,
    failedDocumentCount: 0,
    syncingDocumentCount: 0,
    draftReferenceCount: 0,
    publishedReferenceCount: 0,
    archivedReferenceCount: 0,
    draftReferences: [],
    publishedReferences: [],
    archivedReferences: [],
    ...overrides,
  } as never;
}

function mountDrawer(
  options: {
    kb?: Record<string, unknown>;
    open?: boolean;
    stubChunks?: boolean;
  } = {},
) {
  return mount(KnowledgeDetailDrawer, {
    global: {
      stubs: { KnowledgeChunksDrawer: options.stubChunks ?? true },
    },
    props: {
      knowledge: makeKnowledge(options.kb),
      open: options.open ?? false,
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  state.allowed = new Set<string>();
  api.aiKnowledgeDocuments.mockResolvedValue([]);
  api.aiKnowledgeReferences.mockResolvedValue([]);
  api.aiKnowledgeGrants.mockResolvedValue({});
  api.aiKnowledgeLimits.mockResolvedValue({
    allowedExtensions: ['.pdf'],
    maxDocumentBytes: 1024,
  });
  api.aiKnowledgePreview.mockResolvedValue({
    elapsedMilliseconds: 5,
    items: [],
    trace: null,
  });
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: {
      error: state.message.error,
      success: state.message.success,
      warning: state.message.warning,
    },
  });
});

describe('知识库详情抽屉权限与召回自验', () => {
  it('具备 ai:knowledge:query 且有 ReadBit 时展示召回测试页签', async () => {
    state.allowed = new Set([
      'ai:knowledge:document:list',
      'ai:knowledge:query',
    ]);
    const wrapper = mountDrawer();
    await flushPromises();
    const labels = wrapper.findAll('.tablabel').map((node) => node.text());
    expect(labels).toContain('召回测试');
  });

  it('仅具备 ai:knowledge:read（无 query）且库停用时不展示召回测试页签', async () => {
    state.allowed = new Set([
      'ai:knowledge:document:list',
      'ai:knowledge:read',
    ]);
    const wrapper = mountDrawer({ kb: { status: '1' } });
    await flushPromises();
    const labels = wrapper.findAll('.tablabel').map((node) => node.text());
    expect(labels).not.toContain('召回测试');
  });

  it('召回测试：空查询给出提示，输入后以本库调用预览接口', async () => {
    state.allowed = new Set([
      'ai:knowledge:document:list',
      'ai:knowledge:query',
      'ai:knowledge:read',
    ]);
    const wrapper = mountDrawer({ open: true });
    await flushPromises();
    const runButton = wrapper
      .findAll('button')
      .find((node) => node.text() === '测试召回');
    expect(runButton).toBeTruthy();

    if (!runButton) {
      throw new Error('未找到测试召回按钮');
    }
    await runButton.trigger('click');
    expect(state.message.warning).toHaveBeenCalled();

    await wrapper.find('textarea').setValue('如何报销');
    await runButton.trigger('click');
    await flushPromises();
    expect(api.aiKnowledgePreview).toHaveBeenCalledWith(
      expect.objectContaining({ knowledgeIds: ['k1'], query: '如何报销' }),
    );
  });

  it('问答引用点击透传 chunkId，打开分段并定位', async () => {
    state.allowed = new Set([
      'ai:chat:use',
      'ai:knowledge:document:list',
      'ai:knowledge:query',
      'ai:knowledge:read',
      'ai:knowledge:reference:list',
    ]);
    api.aiKnowledgeDocuments.mockResolvedValue([
      {
        attempts: 0,
        chunkCount: 3,
        fileName: 'a.pdf',
        fileSize: 1,
        id: 100,
        indexGeneration: 1,
        status: 'Ready',
        vectorSyncStatus: 'Synced',
      },
    ]);
    api.aiKnowledgeChunks.mockResolvedValue({
      rows: [{ chunkNo: 5, content: 'x', id: 500, prefixText: '' }],
      total: 1,
    });
    const wrapper = mountDrawer({ open: true, stubChunks: false });
    await flushPromises();
    const dialog = wrapper.findComponent({ name: 'AiDialog' });
    expect(dialog.exists()).toBe(true);
    const platform = dialog.props('platform') as {
      openCitationSource: (citation: {
        chunkId: string;
        documentId: string;
      }) => void;
    };
    platform.openCitationSource({ chunkId: '500', documentId: '100' });
    await flushPromises();
    expect(api.aiKnowledgeChunks).toHaveBeenCalledWith(
      'k1',
      100,
      expect.objectContaining({ chunkId: '500' }),
    );
  });

  it('无原文读取权限时引用点击不打开分段', async () => {
    state.allowed = new Set([
      'ai:chat:use',
      'ai:knowledge:document:list',
      'ai:knowledge:query',
      'ai:knowledge:reference:list',
    ]);
    api.aiKnowledgeDocuments.mockResolvedValue([
      {
        attempts: 0,
        chunkCount: 3,
        fileName: 'a.pdf',
        fileSize: 1,
        id: 100,
        indexGeneration: 1,
        status: 'Ready',
        vectorSyncStatus: 'Synced',
      },
    ]);
    const wrapper = mountDrawer({ open: true, stubChunks: false });
    await flushPromises();
    const dialog = wrapper.findComponent({ name: 'AiDialog' });
    const platform = dialog.props('platform') as {
      openCitationSource: (citation: {
        chunkId: string;
        documentId: string;
      }) => void;
    };
    platform.openCitationSource({ chunkId: '500', documentId: '100' });
    await flushPromises();
    expect(api.aiKnowledgeChunks).not.toHaveBeenCalled();
  });
});
