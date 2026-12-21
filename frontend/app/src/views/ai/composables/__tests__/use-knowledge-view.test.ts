import { createApp, nextTick } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { useKnowledgeView } from '../use-knowledge-view';

const mocks = vi.hoisted(() => ({
  detail: vi.fn(),
  documents: vi.fn(),
  get: vi.fn(),
  list: vi.fn(),
  push: vi.fn(),
  showToast: vi.fn(),
}));

const state = vi.hoisted(() => ({
  online: true,
  permissions: ['ai:knowledge:apply', 'ai:knowledge:read'],
}));

const routeQuery = vi.hoisted(() => ({
  current: {} as Record<string, string>,
}));

vi.mock('@/adapters/mobile-ui', () => ({ showToast: mocks.showToast }));

vi.mock('@mud/core/ai', () => ({
  aiKnowledgeContentPath: (knowledgeId: string, documentId: string) =>
    `/ai/knowledge/${knowledgeId}/${documentId}/content`,
  createAiKnowledgeApi: () => ({
    detail: mocks.detail,
    documents: mocks.documents,
    list: mocks.list,
  }),
}));

vi.mock('@/utils/dict', async () => {
  const { ref } = await import('vue');
  return {
    dictLabel: (_options: unknown, value: string) => value,
    dictStatusClass: (listClass: null | string) => listClass ?? '',
    findDictOption: () => null,
    useDictOptions: () => ref([]),
  };
});

vi.mock('@/utils/inject', () => ({
  useAppEventBus: () => ({ on: vi.fn(() => vi.fn()) }),
  useNetwork: () => ({
    get online() {
      return state.online;
    },
  }),
  useRuntime: () => ({ http: { get: mocks.get } }),
  useSession: () => ({
    hasPermission: (code: string) => state.permissions.includes(code),
  }),
}));

vi.mock('vue-router', () => ({
  // getter 保证每次读取都拿到最新的 query 快照，贴近真实路由的响应式语义
  useRoute: () => ({
    get query() {
      return routeQuery.current;
    },
  }),
  useRouter: () => ({ push: mocks.push }),
}));

type KnowledgeView = ReturnType<typeof useKnowledgeView>;

/** 目录项字段较多，测试只填契约必填项，其余由调用方按需覆盖 */
function catalogItem(overrides: Record<string, unknown> = {}) {
  return {
    canRead: true,
    code: 'AIKB-0001',
    documentCount: 2,
    id: 'k1',
    name: '制度知识库',
    readyDocumentCount: 1,
    ...overrides,
  };
}

function catalogDetail(overrides: Record<string, unknown> = {}) {
  return {
    canRead: true,
    code: 'AIKB-0001',
    documentCount: 2,
    failedDocumentCount: 0,
    id: 'k1',
    name: '制度知识库',
    readyDocumentCount: 1,
    syncingDocumentCount: 1,
    ...overrides,
  };
}

function catalogDocument(overrides: Record<string, unknown> = {}) {
  return {
    canDownloadOriginal: true,
    chunkCount: 3,
    code: 'KBDOC-0001',
    fileName: '员工手册.pdf',
    fileSize: 1024,
    id: 'd1',
    knowledgeId: 'k1',
    status: 'Ready',
    vectorSyncStatus: 'Synced',
    ...overrides,
  };
}

let app: ReturnType<typeof createApp> | undefined;
let view!: KnowledgeView;

async function flush() {
  for (let index = 0; index < 4; index += 1) {
    await new Promise((resolve) => setTimeout(resolve, 0));
    await nextTick();
  }
}

function mount() {
  const root = document.createElement('div');
  document.body.append(root);
  app = createApp({
    setup() {
      view = useKnowledgeView();
    },
    render: () => null,
  });
  app.mount(root);
}

beforeEach(() => {
  state.online = true;
  state.permissions = ['ai:knowledge:apply', 'ai:knowledge:read'];
  routeQuery.current = {};
  mocks.detail.mockReset().mockResolvedValue(catalogDetail());
  mocks.documents
    .mockReset()
    .mockResolvedValue({ rows: [catalogDocument()], total: 1 });
  mocks.list.mockReset().mockResolvedValue({ rows: [catalogItem()], total: 1 });
  mocks.get.mockReset().mockResolvedValue(new Blob(['x']));
  mocks.push.mockReset();
  mocks.showToast.mockReset();
  if (!URL.createObjectURL) {
    URL.createObjectURL = vi.fn(() => 'blob:mock');
    URL.revokeObjectURL = vi.fn();
  }
});

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('useKnowledgeView', () => {
  it('缺少 ai:knowledge:apply 权限时不发请求', async () => {
    state.permissions = ['ai:knowledge:read'];
    mount();
    await flush();

    expect(mocks.list).not.toHaveBeenCalled();
    expect(view.canBrowse.value).toBe(false);
    expect(view.canRead.value).toBe(true);
  });

  it('目录加载失败写入可重试的错误文案，重新加载后恢复', async () => {
    mocks.list.mockRejectedValueOnce(new Error('boom'));
    mount();
    await flush();

    expect(view.items.value).toHaveLength(0);
    // 非业务异常不透出原始 message，统一为通用失败文案
    expect(view.loadError.value).toBe('操作失败，请稍后重试。');

    await view.load();
    expect(view.items.value.map((item) => item.name)).toEqual(['制度知识库']);
    expect(view.loadError.value).toBe('');
  });

  it('打开知识库并发拉详情与文档；离线时拦截并提示', async () => {
    mount();
    const item = catalogItem() as never;
    await view.open(item);

    expect(view.sheetOpen.value).toBe(true);
    expect(view.activeItem.value?.id).toBe('k1');
    expect(view.detail.value?.name).toBe('制度知识库');
    expect(view.documents.value[0]?.fileName).toBe('员工手册.pdf');

    state.online = false;
    await view.open(catalogItem({ id: 'k2' }) as never);
    expect(mocks.showToast).toHaveBeenCalledWith(
      expect.objectContaining({ type: 'fail' }),
    );
    expect(view.sheetOpen.value).toBe(true);
    expect(view.activeItem.value?.id).toBe('k1');
  });

  it('提问入口要求 AI 对话权限、库可读且至少一个就绪文档', async () => {
    state.permissions = ['ai:knowledge:apply'];
    mount();
    await view.open(catalogItem() as never);
    expect(view.canAskLibrary.value).toBe(false);

    app?.unmount();
    app = undefined;
    state.permissions = ['ai:knowledge:apply', 'ai:chat:use'];
    mount();
    await view.open(catalogItem() as never);
    expect(view.canAskLibrary.value).toBe(true);

    mocks.detail.mockResolvedValueOnce(
      catalogDetail({ readyDocumentCount: 0 }) as never,
    );
    await view.open(catalogItem({ id: 'k2' }) as never);
    expect(view.canAskLibrary.value).toBe(false);

    mocks.detail.mockResolvedValueOnce(
      catalogDetail({ canRead: false }) as never,
    );
    await view.open(catalogItem({ id: 'k3' }) as never);
    expect(view.canAskLibrary.value).toBe(false);
  });

  it('就本库提问跳到 AI 对话页并带入库作用域参数', async () => {
    mount();
    await view.open(catalogItem() as never);
    view.askAboutLibrary();

    expect(mocks.push).toHaveBeenCalledWith({
      name: 'ai',
      query: { knowledgeId: 'k1', knowledgeName: '制度知识库' },
    });
  });

  it('引用回跳：命中库与文档时打开并高亮，未命中只提示不白屏', async () => {
    routeQuery.current = { documentId: 'd1', knowledgeId: 'k1' };
    mount();
    await view.bootstrap();

    expect(view.sheetOpen.value).toBe(true);
    expect(view.highlightDocumentId.value).toBe('d1');

    routeQuery.current = { documentId: 'd1', knowledgeId: 'missing' };
    await view.bootstrap();
    expect(mocks.showToast).toHaveBeenCalledWith(
      expect.objectContaining({ type: 'fail' }),
    );
    // 未命中不清空已有定位，避免闪烁
    expect(view.highlightDocumentId.value).toBe('d1');
  });

  it('下载走二进制接口并触发浏览器保存，结束后复位下载态', async () => {
    const clickSpy = vi
      .spyOn(HTMLAnchorElement.prototype, 'click')
      .mockImplementation(() => undefined);
    mount();
    await view.open(catalogItem() as never);

    await view.download(catalogDocument() as never);
    expect(mocks.get).toHaveBeenCalledWith(
      '/ai/knowledge/k1/d1/content',
      expect.objectContaining({ responseType: 'blob' }),
    );
    expect(clickSpy).toHaveBeenCalled();
    expect(view.downloadingId.value).toBeNull();
    clickSpy.mockRestore();
  });

  it('无浏览权限时重新检查只提示，不触发请求', async () => {
    state.permissions = [];
    mount();
    view.recheck();

    expect(mocks.showToast).toHaveBeenCalledWith(
      expect.objectContaining({ type: 'fail' }),
    );
    expect(mocks.list).not.toHaveBeenCalled();
  });
});
