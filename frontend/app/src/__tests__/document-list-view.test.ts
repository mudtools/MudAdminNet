import type { NetworkMonitor } from '@/composables/network';
import type { DocumentItem, DocumentPolicy } from '@mud/contracts/document';

import { createApp, nextTick } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import { eventBusKey, networkKey, runtimeKey } from '@/types/injection';
import { createAppEventBus } from '@/utils/event-bus';
import DocumentListView from '@/views/documents/DocumentListView.vue';
import { createPinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const documentApi = vi.hoisted(() => ({
  documentCategoryTree: vi.fn(),
  documentList: vi.fn(),
  documentPolicy: vi.fn(),
  documentUpload: vi.fn(),
}));

vi.mock('@/api/documents', () => ({
  useDocumentApi: () => documentApi,
}));

const mounted: ReturnType<typeof createApp>[] = [];
const events = createAppEventBus();
let online = true;

const network = {
  get online() {
    return online;
  },
  source: 'h5',
  start: async () => undefined,
  stop: async () => undefined,
} satisfies NetworkMonitor;

const httpGet = vi.fn().mockResolvedValue(null);
const runtime = {
  http: { get: httpGet },
  session: { namespace: 'document-list-test' },
} as never;

function createDocument(overrides: Partial<DocumentItem> = {}): DocumentItem {
  return {
    allowedActions: ['download', 'share', 'view'],
    categoryId: 'cat-1',
    categoryName: '制度文件',
    code: 'DOC-001',
    contentType: 'application/pdf',
    createTime: '2026-01-01T00:00:00.000Z',
    favorite: false,
    fileSize: '2048',
    fileSuffix: 'pdf',
    id: 'doc-1',
    knowledgeImports: [],
    name: '员工手册.pdf',
    ownerId: 'user-1',
    ownerName: '张三',
    status: 'Published',
    tagIds: [],
    tags: [],
    updateTime: '2026-02-01T00:00:00.000Z',
    version: 1,
    ...overrides,
  };
}

function createPolicy(): DocumentPolicy {
  return {
    accessLogRetentionDays: 30,
    allowedExtensions: ['pdf', 'docx'],
    batchDownloadMaxBytes: '104857600',
    batchOperationMaxCount: 50,
    maxUploadBytes: '104857600',
    recycleRetentionDays: 30,
    shareDefaultExpireDays: 7,
    shareMaxExpireDays: 30,
  };
}

function createTestRouter() {
  const stub = { render: () => null };
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: stub },
      { path: '/documents', name: 'documents', component: stub },
      {
        path: '/documents/recycle',
        name: 'documents-recycle',
        component: stub,
      },
      { path: '/documents/:id', name: 'document-detail', component: stub },
    ],
  });
}

async function mountList() {
  const router = createTestRouter();
  await router.push('/documents');
  await router.isReady();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(DocumentListView);
  app.use(createPinia());
  app.use(router);
  app.provide(eventBusKey, events);
  app.provide(networkKey, network);
  app.provide(runtimeKey, runtime);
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

function listItems(root: HTMLElement) {
  return [...root.querySelectorAll('.mud-list-item')];
}

function segmentedButton(root: HTMLElement, label: string) {
  const button = [...root.querySelectorAll('.mud-segmented__item')].find(
    (element) => element.textContent?.trim() === label,
  );
  if (!button) throw new Error(`未找到范围切换项：${label}`);
  return button as HTMLElement;
}

/** 在搜索框里输入关键词并回车，触发列表重置请求。 */
async function search(root: HTMLElement, keyword: string) {
  const input = root.querySelector(
    '.mud-search-bar__input',
  ) as HTMLInputElement;
  input.value = keyword;
  input.dispatchEvent(new Event('input', { bubbles: true }));
  await nextTick();
  input.dispatchEvent(
    new KeyboardEvent('keydown', { bubbles: true, key: 'Enter' }),
  );
  await flush();
}

beforeEach(() => {
  online = true;
  // 字典接口走真实 store 链路：按类型返回标签，其余请求保持空响应
  httpGet.mockReset();
  const docStatusRows = [
    { dictLabel: '草稿', dictValue: 'Draft', listClass: 'default' },
    { dictLabel: '已发布', dictValue: 'Published', listClass: 'success' },
    { dictLabel: '已下架', dictValue: 'Archived', listClass: 'info' },
  ];
  httpGet.mockImplementation(
    (url: unknown, config?: { params?: { dictTypes?: string } }) => {
      if (
        typeof url === 'string' &&
        url.includes('/system/dict/data/type/document_status')
      ) {
        return Promise.resolve(docStatusRows);
      }
      if (url === '/system/dict/data/types') {
        const types = String(config?.params?.dictTypes ?? '')
          .split(',')
          .filter(Boolean);
        const rowsByType: Record<string, typeof docStatusRows> = {
          document_status: docStatusRows,
        };
        return Promise.resolve(
          Object.fromEntries(
            types.map((type) => [type, rowsByType[type] ?? []]),
          ),
        );
      }
      return Promise.resolve(null);
    },
  );
  documentApi.documentPolicy.mockReset();
  documentApi.documentPolicy.mockResolvedValue(createPolicy());
  documentApi.documentCategoryTree.mockReset();
  documentApi.documentCategoryTree.mockResolvedValue([
    { id: 'cat-1', name: '制度文件' },
  ]);
  documentApi.documentList.mockReset();
  documentApi.documentList.mockResolvedValue({
    rows: [createDocument()],
    total: 1,
  });
  documentApi.documentUpload.mockReset();
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('移动端文档列表', () => {
  it('首屏加载中展示骨架，响应回来后渲染文档条目与状态标签', async () => {
    let resolveList: ((value: unknown) => void) | undefined;
    documentApi.documentList.mockReturnValue(
      new Promise((resolve) => {
        resolveList = resolve;
      }),
    );

    const { root } = await mountList();
    await flush();

    // 请求在途：骨架屏占位，不能出现空态
    expect(root.querySelector('.mud-skeleton-group')).not.toBeNull();
    expect(root.querySelector('.mud-empty-state')).toBeNull();

    resolveList?.({ rows: [createDocument()], total: 1 });
    await flush();

    expect(root.querySelector('.mud-skeleton-group')).toBeNull();
    const items = listItems(root);
    expect(items).toHaveLength(1);
    expect(
      items[0]?.querySelector('.mud-list-item__title')?.textContent,
    ).toContain('员工手册.pdf');
    expect(
      items[0]?.querySelector('.mud-list-item__subtitle')?.textContent,
    ).toContain('2.0 KB');
    expect(items[0]?.querySelector('.doc-status')?.textContent?.trim()).toBe(
      '已发布',
    );
    expect(root.querySelector('.doc-footer')?.textContent).toContain(
      '共 1 个文档',
    );
  });

  it('点击文档条目跳转到对应的文档详情', async () => {
    const { root, router } = await mountList();
    await flush();

    listItems(root)[0]?.dispatchEvent(
      new MouseEvent('click', { bubbles: true }),
    );
    await flush();

    expect(router.currentRoute.value.name).toBe('document-detail');
    expect(router.currentRoute.value.params.id).toBe('doc-1');
  });

  it('首屏加载失败展示可重试的错误态，重试后恢复列表', async () => {
    documentApi.documentList.mockRejectedValueOnce(new Error('boom'));
    const { root } = await mountList();
    await flush();

    expect(root.querySelector('.mud-error-state')).not.toBeNull();
    expect(root.querySelector('.mud-error-state__title')?.textContent).toBe(
      '加载失败',
    );
    expect(root.querySelector('.mud-error-state__message')?.textContent).toBe(
      '操作失败，请稍后重试。',
    );
    expect(listItems(root)).toHaveLength(0);

    (
      root.querySelector('.mud-error-state__retry') as HTMLElement
    ).dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await flush();

    expect(root.querySelector('.mud-error-state')).toBeNull();
    expect(listItems(root)).toHaveLength(1);
  });

  it('断网时的错误态标题与文案切换为离线提示', async () => {
    online = false;
    documentApi.documentList.mockRejectedValue(new Error('boom'));
    const { root } = await mountList();
    await flush();

    expect(root.querySelector('.mud-error-state__title')?.textContent).toBe(
      '网络连接已断开',
    );
    expect(root.querySelector('.mud-error-state__message')?.textContent).toBe(
      '网络已断开，请恢复连接后重试。',
    );
    expect(
      root
        .querySelector('.mud-error-state__icon')
        ?.classList.contains('is-offline'),
    ).toBe(true);
  });

  it('已有数据时重新加载失败不会清空列表，只在列表底部提示重试', async () => {
    const { root } = await mountList();
    await flush();
    expect(listItems(root)).toHaveLength(1);

    documentApi.documentList.mockRejectedValue(new Error('boom'));
    await search(root, '手册');

    expect(listItems(root)).toHaveLength(1);
    expect(root.querySelector('.mud-error-state')).toBeNull();
    expect(root.textContent).toContain('操作失败，请稍后重试。');
  });

  it('切换范围会重置分页并按新范围重新请求第一页', async () => {
    const { root } = await mountList();
    await flush();
    documentApi.documentList.mockClear();

    segmentedButton(root, '共享给我').dispatchEvent(
      new MouseEvent('click', { bubbles: true }),
    );
    await flush();

    expect(documentApi.documentList).toHaveBeenCalledTimes(1);
    expect(documentApi.documentList).toHaveBeenCalledWith({
      keyword: undefined,
      pageNum: 1,
      pageSize: 15,
      scope: 'shared',
    });
    expect(
      segmentedButton(root, '共享给我').classList.contains('is-active'),
    ).toBe(true);
  });

  it('搜索关键词回车后带上关键词重新请求', async () => {
    const { root } = await mountList();
    await flush();
    documentApi.documentList.mockClear();

    await search(root, '  手册  ');

    expect(documentApi.documentList).toHaveBeenCalledTimes(1);
    expect(documentApi.documentList).toHaveBeenCalledWith({
      keyword: '手册',
      pageNum: 1,
      pageSize: 15,
      scope: 'mine',
    });
  });

  it('页头提供可达的回收站入口', async () => {
    const { root } = await mountList();
    await flush();

    const link = root.querySelector('.doc-header-link') as HTMLAnchorElement;
    expect(link).not.toBeNull();
    expect(link.getAttribute('aria-label')).toBe('打开我的回收站');
    expect(link.getAttribute('href')).toBe('/documents/recycle');
  });
});
