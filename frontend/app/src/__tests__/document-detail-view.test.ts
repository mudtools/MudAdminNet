import type { NetworkMonitor } from '@/composables/network';
import type { DocumentItem, DocumentPolicy } from '@mud/contracts/document';

import { createApp, nextTick } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import { eventBusKey, networkKey, runtimeKey } from '@/types/injection';
import { createAppEventBus } from '@/utils/event-bus';
import DocumentDetailView from '@/views/documents/DocumentDetailView.vue';
import { createPinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mobileUi = vi.hoisted(() => ({
  alert: vi.fn(),
  confirm: vi.fn(),
  showToast: vi.fn(),
}));

vi.mock('@/adapters/mobile-ui', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/adapters/mobile-ui')>();
  return {
    ...actual,
    Dialog: {
      ...actual.Dialog,
      alert: mobileUi.alert,
      confirm: mobileUi.confirm,
    },
    showToast: mobileUi.showToast,
  };
});

const documentApi = vi.hoisted(() => ({
  documentDetail: vi.fn(),
  documentDownload: vi.fn(),
  documentFavoriteAdd: vi.fn(),
  documentFavoriteRemove: vi.fn(),
  documentPolicy: vi.fn(),
  documentPreview: vi.fn(),
  documentPublicShareContent: vi.fn(),
  documentRecyclePreview: vi.fn(),
  documentShareCreate: vi.fn(),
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
  session: { namespace: 'document-detail-test' },
} as never;

function createDocument(overrides: Partial<DocumentItem> = {}): DocumentItem {
  return {
    allowedActions: ['download', 'share', 'view'],
    categoryId: 'cat-1',
    categoryName: '制度文件',
    code: 'DOC-001',
    contentType: 'application/zip',
    createTime: '2026-01-01T00:00:00.000Z',
    favorite: false,
    fileSize: '2048',
    // 用不支持在线预览的后缀，避免预览弹层在测试里发起额外的内容请求
    fileSuffix: 'zip',
    id: 'doc-1',
    knowledgeImports: [],
    name: '归档包.zip',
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
    allowedExtensions: ['pdf', 'zip'],
    batchDownloadMaxBytes: '104857600',
    batchOperationMaxCount: 50,
    maxUploadBytes: '104857600',
    recycleRetentionDays: 30,
    shareDefaultExpireDays: 7,
    shareMaxExpireDays: 30,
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
      { path: '/documents', name: 'documents', component: stub },
      { path: '/documents/:id', name: 'document-detail', component: stub },
    ],
  });
}

async function mountDetail(id = 'doc-1') {
  const router = createTestRouter();
  await router.push(`/documents/${id}`);
  await router.isReady();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(DocumentDetailView);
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

function actionButton(root: HTMLElement, label: string) {
  const button = [...root.querySelectorAll('.doc-action')].find((element) =>
    element.textContent?.includes(label),
  );
  if (!button) throw new Error(`未找到操作按钮：${label}`);
  return button as HTMLButtonElement;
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
  mobileUi.alert.mockReset();
  mobileUi.confirm.mockReset();
  mobileUi.showToast.mockReset();
  mobileUi.alert.mockResolvedValue(undefined);
  mobileUi.confirm.mockResolvedValue(undefined);
  for (const fn of Object.values(documentApi)) fn.mockReset();
  documentApi.documentDetail.mockResolvedValue(createDocument());
  documentApi.documentPolicy.mockResolvedValue(createPolicy());
  documentApi.documentDownload.mockResolvedValue(new Blob(['x']));
  documentApi.documentFavoriteAdd.mockResolvedValue(undefined);
  documentApi.documentFavoriteRemove.mockResolvedValue(undefined);
  documentApi.documentShareCreate.mockResolvedValue({
    id: 'share-1',
    shareCode: 'abc123',
  });
  // 预览弹层内容接口一律拒绝，弹层本身是隐藏的，不影响断言
  documentApi.documentPreview.mockRejectedValue(new Error('未提供预览'));
  documentApi.documentPublicShareContent.mockRejectedValue(
    new Error('未提供预览'),
  );
  documentApi.documentRecyclePreview.mockRejectedValue(new Error('未提供预览'));
  if (!URL.createObjectURL) {
    URL.createObjectURL = vi.fn(() => 'blob:mock');
    URL.revokeObjectURL = vi.fn();
  }
  Object.defineProperty(navigator, 'clipboard', {
    configurable: true,
    value: { writeText: vi.fn().mockResolvedValue(undefined) },
  });
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('移动端文档详情', () => {
  it('首屏加载中展示骨架，响应回来后渲染基本信息与可用操作', async () => {
    const detail = deferred<DocumentItem>();
    documentApi.documentDetail.mockReturnValue(detail.promise);

    const { root } = await mountDetail();
    await flush();

    expect(root.querySelector('.mud-skeleton-group')).not.toBeNull();
    expect(root.querySelector('.doc-detail')).toBeNull();

    detail.resolve(createDocument());
    await flush();

    expect(root.querySelector('.mud-skeleton-group')).toBeNull();
    expect(root.querySelector('.doc-detail')).not.toBeNull();
    expect(root.querySelector('.doc-meta')?.textContent).toContain(
      '归档包.zip',
    );
    expect(root.querySelector('.doc-status')?.textContent?.trim()).toBe(
      '已发布',
    );
    expect(actionButton(root, '预览')).not.toBeNull();
    expect(actionButton(root, '下载')).not.toBeNull();
    expect(actionButton(root, '分享')).not.toBeNull();
    expect(actionButton(root, '加入收藏')).not.toBeNull();
  });

  it('路由参数变化时按新 id 重新拉取，且旧响应不会覆盖新文档', async () => {
    const first = deferred<DocumentItem>();
    const second = deferred<DocumentItem>();
    documentApi.documentDetail.mockImplementation((id: string) =>
      id === 'doc-1' ? first.promise : second.promise,
    );

    const { root, router } = await mountDetail('doc-1');
    await flush();

    await router.push('/documents/doc-2');
    await flush();
    expect(documentApi.documentDetail).toHaveBeenLastCalledWith('doc-2');

    // 先让新文档回来，再让旧文档的慢响应回来
    second.resolve(createDocument({ id: 'doc-2', name: '新文档.zip' }));
    await flush();
    first.resolve(createDocument({ id: 'doc-1', name: '旧文档.zip' }));
    await flush();

    expect(root.querySelector('.doc-meta')?.textContent).toContain(
      '新文档.zip',
    );
    expect(root.querySelector('.doc-meta')?.textContent).not.toContain(
      '旧文档.zip',
    );
  });

  it('首屏加载失败展示可重试的错误态，重试后恢复详情', async () => {
    documentApi.documentDetail.mockRejectedValueOnce(new Error('boom'));
    const { root } = await mountDetail();
    await flush();

    expect(root.querySelector('.mud-error-state__title')?.textContent).toBe(
      '加载失败',
    );
    expect(root.querySelector('.doc-detail')).toBeNull();

    click(must(root.querySelector('.mud-error-state__retry')));
    await flush();

    expect(root.querySelector('.mud-error-state')).toBeNull();
    expect(root.querySelector('.doc-detail')).not.toBeNull();
  });

  it('收藏按钮防重：连续点击只提交一次，成功后切换为取消收藏', async () => {
    const pending = deferred<undefined>();
    documentApi.documentFavoriteAdd.mockReturnValue(pending.promise);
    const { root } = await mountDetail();
    await flush();

    const button = actionButton(root, '加入收藏');
    click(button);
    click(button);
    await flush();

    expect(documentApi.documentFavoriteAdd).toHaveBeenCalledTimes(1);
    expect(documentApi.documentFavoriteAdd).toHaveBeenCalledWith('doc-1');

    pending.resolve(undefined);
    await flush();

    expect(actionButton(root, '取消收藏')).not.toBeNull();
    expect(mobileUi.showToast).toHaveBeenCalledWith({ message: '已加入收藏' });
  });

  it('收藏失败时给出失败提示且不翻转收藏状态', async () => {
    documentApi.documentFavoriteAdd.mockRejectedValue(new Error('boom'));
    const { root } = await mountDetail();
    await flush();

    click(actionButton(root, '加入收藏'));
    await flush();

    expect(mobileUi.showToast).toHaveBeenCalledWith({
      message: '操作失败，请稍后重试。',
      type: 'fail',
    });
    expect(actionButton(root, '加入收藏')).not.toBeNull();
  });

  it('下载按钮防重：连续点击只发起一次下载请求', async () => {
    const pending = deferred<Blob>();
    documentApi.documentDownload.mockReturnValue(pending.promise);
    const { root } = await mountDetail();
    await flush();

    const button = actionButton(root, '下载');
    click(button);
    click(button);
    await flush();

    expect(documentApi.documentDownload).toHaveBeenCalledTimes(1);

    pending.resolve(new Blob(['x']));
    await flush();
    expect(actionButton(root, '下载').disabled).toBe(false);
  });

  it('断网时下载与分享都不发请求，只提示网络已断开', async () => {
    online = false;
    const { root } = await mountDetail();
    await flush();

    click(actionButton(root, '下载'));
    await flush();
    click(actionButton(root, '分享'));
    await flush();

    expect(documentApi.documentDownload).not.toHaveBeenCalled();
    expect(documentApi.documentShareCreate).not.toHaveBeenCalled();
    expect(mobileUi.showToast).toHaveBeenCalledTimes(2);
    expect(mobileUi.showToast).toHaveBeenCalledWith({
      message: '网络已断开，请恢复连接后重试',
      type: 'fail',
    });
  });

  it('分享先二次确认：取消不产生分享记录，确认后创建并复制链接', async () => {
    const { root } = await mountDetail();
    await flush();

    // 用户取消：Vant Dialog 以字符串 action 拒绝
    mobileUi.confirm.mockRejectedValueOnce('cancel');
    click(actionButton(root, '分享'));
    await flush();
    expect(documentApi.documentShareCreate).not.toHaveBeenCalled();

    mobileUi.confirm.mockResolvedValueOnce(undefined);
    click(actionButton(root, '分享'));
    await flush();

    expect(documentApi.documentShareCreate).toHaveBeenCalledTimes(1);
    const payload = documentApi.documentShareCreate.mock.calls[0]?.[0] as {
      documentId: string;
      expireTime: string;
    };
    expect(payload.documentId).toBe('doc-1');
    expect(Number.isNaN(Date.parse(payload.expireTime))).toBe(false);

    const copied = (navigator.clipboard.writeText as ReturnType<typeof vi.fn>)
      .mock.calls[0]?.[0] as string;
    expect(copied).toContain('/s/abc123');
    expect(mobileUi.showToast).toHaveBeenCalledWith({
      message: '分享链接已复制',
    });
  });
});
