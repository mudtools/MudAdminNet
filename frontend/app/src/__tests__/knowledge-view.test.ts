import type { NetworkMonitor } from '@/composables/network';
import type { SessionController } from '@/session/controller';
import type {
  AiKnowledgeCatalogDetail,
  AiKnowledgeCatalogDocument,
  AiKnowledgeCatalogItem,
} from '@mud/contracts/ai';

import { createApp, nextTick } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import {
  eventBusKey,
  networkKey,
  runtimeKey,
  sessionKey,
} from '@/types/injection';
import { createAppEventBus } from '@/utils/event-bus';
import KnowledgeView from '@/views/ai/KnowledgeView.vue';
import { createPinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mobileUi = vi.hoisted(() => ({ showToast: vi.fn() }));

vi.mock('@/adapters/mobile-ui', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/adapters/mobile-ui')>();
  return { ...actual, showToast: mobileUi.showToast };
});

const knowledgeApi = vi.hoisted(() => ({
  detail: vi.fn(),
  documents: vi.fn(),
  list: vi.fn(),
}));

vi.mock('@mud/core/ai', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/core/ai')>();
  return { ...actual, createAiKnowledgeApi: () => knowledgeApi };
});

const mounted: ReturnType<typeof createApp>[] = [];
const events = createAppEventBus();
const httpGet = vi.fn();
let online = true;
let permissions: string[] = ['ai:knowledge:apply', 'ai:knowledge:read'];

const network = {
  get online() {
    return online;
  },
  source: 'h5',
  start: async () => undefined,
  stop: async () => undefined,
} satisfies NetworkMonitor;

const session = {
  get authenticated() {
    return true;
  },
  hasPermission: (code: string) => permissions.includes(code),
} as unknown as SessionController;

const runtime = {
  http: { get: httpGet },
  session: { namespace: 'knowledge-view-test' },
} as never;

function createItem(
  overrides: Partial<AiKnowledgeCatalogItem> = {},
): AiKnowledgeCatalogItem {
  return {
    canRead: true,
    code: 'KB-2026-0001',
    documentCount: 4,
    id: 'k1',
    name: '制度知识库',
    readyDocumentCount: 3,
    ...overrides,
  };
}

function createDetail(
  overrides: Partial<AiKnowledgeCatalogDetail> = {},
): AiKnowledgeCatalogDetail {
  return {
    canRead: true,
    code: 'KB-2026-0001',
    documentCount: 4,
    failedDocumentCount: 0,
    id: 'k1',
    name: '制度知识库',
    readyDocumentCount: 3,
    syncingDocumentCount: 1,
    ...overrides,
  };
}

function createDocument(
  overrides: Partial<AiKnowledgeCatalogDocument> = {},
): AiKnowledgeCatalogDocument {
  return {
    canDownloadOriginal: true,
    chunkCount: 12,
    code: 'KBDOC-2026-000001',
    fileName: '员工手册.pdf',
    fileSize: 2048,
    id: 'd1',
    knowledgeId: 'k1',
    status: 'Ready',
    vectorSyncStatus: 'Ready',
    ...overrides,
  };
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, reject, resolve };
}

function createTestRouter() {
  const stub = { render: () => null };
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: stub },
      { path: '/ai', name: 'ai', component: stub },
      { path: '/ai/knowledge', name: 'ai-knowledge', component: stub },
    ],
  });
}

async function mountKnowledge(path = '/ai/knowledge') {
  const router = createTestRouter();
  await router.push(path);
  await router.isReady();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(KnowledgeView);
  app.use(createPinia());
  app.use(router);
  app.provide(eventBusKey, events);
  app.provide(networkKey, network);
  app.provide(runtimeKey, runtime);
  app.provide(sessionKey, session);
  app.mount(root);
  mounted.push(app);
  return { root, router };
}

async function flush() {
  for (let index = 0; index < 4; index += 1) {
    await new Promise((resolve) => setTimeout(resolve, 0));
    await nextTick();
  }
}

function click(element: Element) {
  element.dispatchEvent(new MouseEvent('click', { bubbles: true }));
}

function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) throw new Error('未找到目标元素');
  return value;
}

beforeEach(() => {
  online = true;
  permissions = ['ai:knowledge:apply', 'ai:knowledge:read'];
  mobileUi.showToast.mockReset();
  httpGet.mockReset();
  // 字典接口走真实 store 链路：按类型返回标签，其余请求（下载等）回退二进制
  const knowledgeDocStatusRows = [
    { dictLabel: '待处理', dictValue: 'Pending', listClass: 'info' },
    { dictLabel: '处理中', dictValue: 'Processing', listClass: 'primary' },
    { dictLabel: '已就绪', dictValue: 'Ready', listClass: 'success' },
    { dictLabel: '失败', dictValue: 'Failed', listClass: 'danger' },
    { dictLabel: '已取消', dictValue: 'Cancelled', listClass: 'default' },
  ];
  httpGet.mockImplementation(
    (url: unknown, config?: { params?: { dictTypes?: string } }) => {
      if (
        typeof url === 'string' &&
        url.includes('/system/dict/data/type/ai_knowledge_doc_status')
      ) {
        return Promise.resolve(knowledgeDocStatusRows);
      }
      if (url === '/system/dict/data/types') {
        const types = String(config?.params?.dictTypes ?? '')
          .split(',')
          .filter(Boolean);
        const rowsByType: Record<string, typeof knowledgeDocStatusRows> = {
          ai_knowledge_doc_status: knowledgeDocStatusRows,
        };
        return Promise.resolve(
          Object.fromEntries(
            types.map((type) => [type, rowsByType[type] ?? []]),
          ),
        );
      }
      return Promise.resolve(new Blob(['x']));
    },
  );
  knowledgeApi.list.mockReset();
  knowledgeApi.list.mockResolvedValue({ rows: [createItem()], total: 1 });
  knowledgeApi.detail.mockReset();
  knowledgeApi.detail.mockResolvedValue(createDetail());
  knowledgeApi.documents.mockReset();
  knowledgeApi.documents.mockResolvedValue({
    rows: [createDocument()],
    total: 1,
  });
  if (!URL.createObjectURL) {
    URL.createObjectURL = vi.fn(() => 'blob:mock');
    URL.revokeObjectURL = vi.fn();
  }
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('移动端 AI 知识库', () => {
  it('缺少 ai:knowledge:apply 权限时不发请求，只给出无权限说明', async () => {
    permissions = ['ai:knowledge:read'];
    const { root } = await mountKnowledge();
    await flush();

    expect(knowledgeApi.list).not.toHaveBeenCalled();
    expect(root.querySelector('.mud-empty-state__title')?.textContent).toBe(
      '无访问权限',
    );
    expect(
      root.querySelector('.mud-empty-state__description')?.textContent,
    ).toContain('ai:knowledge:apply');

    click(must(root.querySelector('.knowledge-retry')));
    await flush();

    expect(knowledgeApi.list).not.toHaveBeenCalled();
    expect(mobileUi.showToast).toHaveBeenCalledWith({
      message: '仍未获得 ai:knowledge:apply 权限',
      type: 'fail',
    });
  });

  it('只有 apply 权限时可浏览目录与文档列表，但不出下载入口', async () => {
    permissions = ['ai:knowledge:apply'];
    const { root } = await mountKnowledge();
    await flush();

    expect(knowledgeApi.list).toHaveBeenCalledTimes(1);

    click(must(root.querySelector('.mud-list-item')));
    await flush();

    expect(root.querySelector('.knowledge-doc__name')?.textContent).toBe(
      '员工手册.pdf',
    );
    expect(root.querySelector('.knowledge-download')).toBeNull();
    expect(root.querySelector('.knowledge-permission')?.textContent).toContain(
      'ai:knowledge:read',
    );
  });

  it('首屏加载中展示骨架，成功后渲染知识库目录', async () => {
    const pending = deferred<{
      rows: AiKnowledgeCatalogItem[];
      total: number;
    }>();
    knowledgeApi.list.mockReturnValue(pending.promise);

    const { root } = await mountKnowledge();
    await flush();
    expect(root.querySelector('.mud-skeleton-group')).not.toBeNull();

    pending.resolve({ rows: [createItem()], total: 1 });
    await flush();

    expect(root.querySelector('.mud-skeleton-group')).toBeNull();
    const item = root.querySelector('.mud-list-item');
    expect(item?.querySelector('.mud-list-item__title')?.textContent).toContain(
      '制度知识库',
    );
    expect(item?.querySelector('.mud-list-item__subtitle')?.textContent).toBe(
      '3 / 4 个文档就绪',
    );
  });

  it('目录为空时展示空态', async () => {
    knowledgeApi.list.mockResolvedValue({ rows: [], total: 0 });
    const { root } = await mountKnowledge();
    await flush();

    expect(root.querySelector('.mud-empty-state__title')?.textContent).toBe(
      '暂无可用知识库',
    );
    expect(root.querySelector('.knowledge-list')).toBeNull();
  });

  it('加载失败展示可重试的错误态，重试后恢复目录', async () => {
    knowledgeApi.list.mockRejectedValueOnce(new Error('boom'));
    const { root } = await mountKnowledge();
    await flush();

    expect(root.querySelector('.mud-error-state__title')?.textContent).toBe(
      '加载失败',
    );

    click(must(root.querySelector('.mud-error-state__retry')));
    await flush();

    expect(root.querySelector('.mud-error-state')).toBeNull();
    expect(root.querySelectorAll('.mud-list-item')).toHaveLength(1);
  });

  it('断网时打开知识库不拉详情，只提示网络已断开', async () => {
    online = false;
    const { root } = await mountKnowledge();
    await flush();

    click(must(root.querySelector('.mud-list-item')));
    await flush();

    expect(knowledgeApi.detail).not.toHaveBeenCalled();
    expect(knowledgeApi.documents).not.toHaveBeenCalled();
    expect(mobileUi.showToast).toHaveBeenCalledWith({
      message: '网络已断开，请恢复连接后重试',
      type: 'fail',
    });
  });

  it('打开知识库后弹层先骨架再渲染详情与文档列表', async () => {
    const pending = deferred<AiKnowledgeCatalogDetail>();
    knowledgeApi.detail.mockReturnValue(pending.promise);

    const { root } = await mountKnowledge();
    await flush();

    click(must(root.querySelector('.mud-list-item')));
    await flush();
    expect(root.querySelector('.mud-sheet__title')?.textContent).toBe(
      '制度知识库',
    );
    expect(root.querySelector('.mud-sheet .mud-skeleton-group')).not.toBeNull();

    pending.resolve(createDetail());
    await flush();

    expect(root.querySelector('.knowledge-doc__name')?.textContent).toBe(
      '员工手册.pdf',
    );
    expect(root.querySelector('.knowledge-tag')?.textContent?.trim()).toBe(
      '已就绪',
    );
    expect(root.querySelector('.knowledge-doc__meta')?.textContent).toContain(
      '12 段',
    );
    expect(root.querySelector('.knowledge-download')).not.toBeNull();
  });

  it('下载按钮防重：连续点击只发起一次原文下载请求', async () => {
    const pending = deferred<Blob>();
    httpGet.mockReturnValue(pending.promise);
    const { root } = await mountKnowledge();
    await flush();

    click(must(root.querySelector('.mud-list-item')));
    await flush();

    const download = root.querySelector(
      '.knowledge-download',
    ) as HTMLButtonElement;
    click(download);
    click(download);
    await flush();

    // 挂载时会先拉一次字典，防重统计只看原文下载地址
    const downloadCalls = httpGet.mock.calls.filter(
      ([url]) => url === '/ai/knowledge/k1/documents/d1/content',
    );
    expect(downloadCalls).toHaveLength(1);
    expect(httpGet).toHaveBeenCalledWith(
      '/ai/knowledge/k1/documents/d1/content',
      {
        isTransformResponse: false,
        responseType: 'blob',
      },
    );
    expect(download.textContent).toContain('下载中');

    pending.resolve(new Blob(['x']));
    await flush();
    expect(
      (root.querySelector('.knowledge-download') as HTMLButtonElement)
        .textContent,
    ).toContain('下载');
  });

  it('服务端判定不可读时不渲染下载入口，只提示仅可浏览', async () => {
    knowledgeApi.detail.mockResolvedValue(createDetail({ canRead: false }));
    const { root } = await mountKnowledge();
    await flush();

    click(must(root.querySelector('.mud-list-item')));
    await flush();

    expect(root.querySelector('.knowledge-permission')?.textContent).toContain(
      '仅可浏览目录与文档列表',
    );
    expect(root.querySelector('.knowledge-download')).toBeNull();
    expect(root.querySelector('.knowledge-doc__name')?.textContent).toBe(
      '员工手册.pdf',
    );
  });

  it('原文下载能力位为 false 或缺省时不渲染下载入口', async () => {
    const { root } = await mountKnowledge();
    await flush();

    knowledgeApi.documents.mockResolvedValue({
      rows: [
        createDocument({ canDownloadOriginal: false }),
        createDocument({
          canDownloadOriginal: undefined,
          fileName: '导入文档.pdf',
          id: 'd2',
        }),
      ],
      total: 2,
    });
    click(must(root.querySelector('.mud-list-item')));
    await flush();

    expect(root.querySelectorAll('.knowledge-doc__name')).toHaveLength(2);
    expect(root.querySelector('.knowledge-download')).toBeNull();
  });

  it('有 ai:chat:use 时可从库详情「就本库提问」，带上库作用域跳转 AI 页', async () => {
    permissions = ['ai:knowledge:apply', 'ai:chat:use'];
    const { root, router } = await mountKnowledge();
    await flush();

    click(must(root.querySelector('.mud-list-item')));
    await flush();

    const ask = must(root.querySelector('.knowledge-ask')) as HTMLButtonElement;
    expect(ask.textContent).toContain('就本库提问');

    click(ask);
    await flush();

    expect(router.currentRoute.value.name).toBe('ai');
    expect(router.currentRoute.value.query).toMatchObject({
      knowledgeId: 'k1',
      knowledgeName: '制度知识库',
    });
  });

  it('没有 ai:chat:use 时不展示「就本库提问」入口', async () => {
    permissions = ['ai:knowledge:apply', 'ai:knowledge:read'];
    const { root } = await mountKnowledge();
    await flush();

    click(must(root.querySelector('.mud-list-item')));
    await flush();

    expect(root.querySelector('.knowledge-ask')).toBeNull();
  });

  it('库不可读时即使有对话权限也不展示「就本库提问」', async () => {
    permissions = ['ai:knowledge:apply', 'ai:chat:use'];
    knowledgeApi.detail.mockResolvedValue(createDetail({ canRead: false }));
    const { root } = await mountKnowledge();
    await flush();

    click(must(root.querySelector('.mud-list-item')));
    await flush();

    expect(root.querySelector('.knowledge-ask')).toBeNull();
  });

  it('引用回跳时按 query 自动打开知识库并高亮文档', async () => {
    const { root } = await mountKnowledge(
      '/ai/knowledge?knowledgeId=k1&documentId=d1',
    );
    await flush();

    expect(knowledgeApi.detail).toHaveBeenCalledWith('k1');
    expect(root.querySelector('.knowledge-doc--highlight')).not.toBeNull();
  });

  it('引用回跳定位不到文档时给出提示且不白屏', async () => {
    const { root } = await mountKnowledge(
      '/ai/knowledge?knowledgeId=k1&documentId=missing',
    );
    await flush();

    expect(mobileUi.showToast).toHaveBeenCalledWith({
      message: '未找到对应的知识文档，可能已重建索引或权限变更',
      type: 'fail',
    });
    expect(root.querySelector('.knowledge-doc--highlight')).toBeNull();
    expect(root.querySelector('.knowledge-doc__name')?.textContent).toBe(
      '员工手册.pdf',
    );
  });
});
