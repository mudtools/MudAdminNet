import type { NetworkMonitor } from '@/composables/network';
import type { DocumentRecycleItem } from '@mud/contracts/document';

import { createApp, nextTick } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import { eventBusKey, networkKey, runtimeKey } from '@/types/injection';
import { createAppEventBus } from '@/utils/event-bus';
import DocumentRecycleView from '@/views/documents/DocumentRecycleView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mobileUi = vi.hoisted(() => ({ confirm: vi.fn(), showToast: vi.fn() }));

vi.mock('@/adapters/mobile-ui', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/adapters/mobile-ui')>();
  return {
    ...actual,
    Dialog: { ...actual.Dialog, confirm: mobileUi.confirm },
    showToast: mobileUi.showToast,
  };
});

const documentApi = vi.hoisted(() => ({
  documentRecycleClear: vi.fn(),
  documentRecycleList: vi.fn(),
  documentRecyclePolicy: vi.fn(),
  documentRecyclePurge: vi.fn(),
  documentRecycleRestore: vi.fn(),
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

const runtime = {
  http: { get: vi.fn().mockResolvedValue(null) },
  session: { namespace: 'document-recycle-test' },
} as never;

function createItem(
  overrides: Partial<DocumentRecycleItem> = {},
): DocumentRecycleItem {
  return {
    allowedActions: [],
    categoryId: 'cat-1',
    categoryName: '制度文件',
    code: 'DOC-001',
    contentType: 'application/pdf',
    createTime: '2026-01-01T00:00:00.000Z',
    deletedByName: '李四',
    deletedTime: new Date().toISOString(),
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
      {
        path: '/documents/recycle',
        name: 'documents-recycle',
        component: stub,
      },
    ],
  });
}

async function mountRecycle() {
  const router = createTestRouter();
  await router.push('/documents/recycle');
  await router.isReady();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(DocumentRecycleView);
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

function rows(root: HTMLElement) {
  return [...root.querySelectorAll<HTMLElement>('.recycle-item')];
}

function button(root: HTMLElement, label: string, scope: ParentNode = root) {
  const element = [...scope.querySelectorAll('button')].find(
    (candidate) => candidate.textContent?.trim() === label,
  );
  if (!element) throw new Error(`未找到按钮：${label}`);
  return element as HTMLButtonElement;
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
  mobileUi.confirm.mockReset();
  mobileUi.confirm.mockResolvedValue(undefined);
  mobileUi.showToast.mockReset();
  for (const fn of Object.values(documentApi)) fn.mockReset();
  documentApi.documentRecyclePolicy.mockResolvedValue({
    recycleRetentionDays: 30,
  });
  documentApi.documentRecycleList.mockResolvedValue({
    rows: [createItem()],
    total: 1,
  });
  documentApi.documentRecycleRestore.mockResolvedValue(undefined);
  documentApi.documentRecyclePurge.mockResolvedValue(undefined);
  documentApi.documentRecycleClear.mockResolvedValue(3);
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('移动端文档回收站', () => {
  it('首屏加载中展示骨架，成功后渲染条目与保留策略提示', async () => {
    const pending = deferred<{ rows: DocumentRecycleItem[]; total: number }>();
    documentApi.documentRecycleList.mockReturnValue(pending.promise);

    const { root } = await mountRecycle();
    await flush();

    expect(root.querySelector('.mud-skeleton-group')).not.toBeNull();
    expect(root.querySelector('.recycle-policy')?.textContent).toBe(
      '文档保留 30 天，到期后自动清理。',
    );

    pending.resolve({ rows: [createItem()], total: 1 });
    await flush();

    expect(root.querySelector('.mud-skeleton-group')).toBeNull();
    const items = rows(root);
    expect(items).toHaveLength(1);
    expect(items[0]?.querySelector('.recycle-item__title')?.textContent).toBe(
      '员工手册.pdf',
    );
    expect(items[0]?.textContent).toContain('剩余 30 天');
    expect(items[0]?.textContent).toContain('李四');
  });

  it('保留策略取不到时展示未配置文案，列表不受影响', async () => {
    documentApi.documentRecyclePolicy.mockRejectedValue(new Error('boom'));
    const { root } = await mountRecycle();
    await flush();

    expect(root.querySelector('.recycle-policy')?.textContent).toBe(
      '回收站保留策略未配置。',
    );
    expect(rows(root)).toHaveLength(1);
  });

  it('首屏加载失败展示可重试的错误态，重试后恢复列表', async () => {
    documentApi.documentRecycleList.mockRejectedValueOnce(new Error('boom'));
    const { root } = await mountRecycle();
    await flush();

    expect(root.querySelector('.mud-error-state__title')?.textContent).toBe(
      '加载失败',
    );
    expect(rows(root)).toHaveLength(0);

    click(must(root.querySelector('.mud-error-state__retry')));
    await flush();

    expect(root.querySelector('.mud-error-state')).toBeNull();
    expect(rows(root)).toHaveLength(1);
  });

  it('恢复需二次确认：用户取消时静默返回，不发请求也不提示', async () => {
    mobileUi.confirm.mockRejectedValue('cancel');
    const { root } = await mountRecycle();
    await flush();

    click(button(must(rows(root)[0]), '恢复'));
    await flush();

    expect(mobileUi.confirm).toHaveBeenCalledTimes(1);
    expect(documentApi.documentRecycleRestore).not.toHaveBeenCalled();
    expect(mobileUi.showToast).not.toHaveBeenCalled();
  });

  it('恢复成功后提示并重新拉取列表', async () => {
    const { root } = await mountRecycle();
    await flush();
    documentApi.documentRecycleList.mockResolvedValue({ rows: [], total: 0 });

    click(button(must(rows(root)[0]), '恢复'));
    await flush();

    expect(documentApi.documentRecycleRestore).toHaveBeenCalledWith(['doc-1']);
    expect(mobileUi.showToast).toHaveBeenCalledWith({ message: '文档已恢复' });
    expect(documentApi.documentRecycleList).toHaveBeenCalledTimes(2);
    expect(rows(root)).toHaveLength(0);
  });

  it('恢复接口失败时给出失败提示，条目仍留在回收站', async () => {
    documentApi.documentRecycleRestore.mockRejectedValue(new Error('boom'));
    const { root } = await mountRecycle();
    await flush();

    click(button(must(rows(root)[0]), '恢复'));
    await flush();

    expect(mobileUi.showToast).toHaveBeenCalledWith({
      message: '操作失败，请稍后重试。',
      type: 'fail',
    });
    expect(rows(root)).toHaveLength(1);
  });

  it('彻底删除防重：确认框打开期间重复点击只弹一次、只提交一次', async () => {
    const confirm = deferred<undefined>();
    mobileUi.confirm.mockReturnValue(confirm.promise);
    const { root } = await mountRecycle();
    await flush();

    const remove = button(must(rows(root)[0]), '删除');
    click(remove);
    click(remove);
    await flush();

    expect(mobileUi.confirm).toHaveBeenCalledTimes(1);
    expect(documentApi.documentRecyclePurge).not.toHaveBeenCalled();

    confirm.resolve(undefined);
    await flush();

    expect(documentApi.documentRecyclePurge).toHaveBeenCalledTimes(1);
    expect(documentApi.documentRecyclePurge).toHaveBeenCalledWith(['doc-1']);
    expect(mobileUi.showToast).toHaveBeenCalledWith({
      message: '文档已彻底删除',
    });
  });

  it('清空回收站防重：重复点击只提交一次，成功后提示清空数量', async () => {
    const clearing = deferred<number>();
    documentApi.documentRecycleClear.mockReturnValue(clearing.promise);
    const { root } = await mountRecycle();
    await flush();

    const clear = root.querySelector('.recycle-clear') as HTMLButtonElement;
    click(clear);
    click(clear);
    await flush();

    expect(mobileUi.confirm).toHaveBeenCalledTimes(1);
    expect(documentApi.documentRecycleClear).toHaveBeenCalledTimes(1);

    clearing.resolve(3);
    await flush();

    expect(mobileUi.showToast).toHaveBeenCalledWith({
      message: '已清空 3 个文档',
    });
    expect(documentApi.documentRecycleList).toHaveBeenCalledTimes(2);
  });
});
