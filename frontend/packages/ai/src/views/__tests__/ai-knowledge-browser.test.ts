import type {
  AiKnowledgeCatalogDetail,
  AiKnowledgeCatalogDocument,
  AiKnowledgeCatalogItem,
} from '@mud/contracts/ai';

import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import AiKnowledgeBrowser from '../ai-knowledge-browser.vue';

const messageMock = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('antdv-next', async (importOriginal) => {
  const actual = await importOriginal<typeof import('antdv-next')>();
  return { ...actual, message: messageMock };
});

/** 内嵌问答只验证入口开合，对话本体由 AI 对话自身测试覆盖 */
vi.mock('../ai-dialog.vue', () => ({
  default: defineComponent({ render: () => null }),
}));

// antdv Table 依赖 ResizeObserver，happy-dom 未实现
if (!globalThis.ResizeObserver) {
  globalThis.ResizeObserver = class {
    disconnect() {}
    observe() {}
    unobserve() {}
  } as unknown as typeof ResizeObserver;
}

function catalogItem(
  overrides: Partial<AiKnowledgeCatalogItem> = {},
): AiKnowledgeCatalogItem {
  return {
    canRead: true,
    code: 'AIKB-2026-0001',
    documentCount: 2,
    id: 'k1',
    name: '制度知识库',
    readyDocumentCount: 1,
    ...overrides,
  };
}

function catalogDetail(
  overrides: Partial<AiKnowledgeCatalogDetail> = {},
): AiKnowledgeCatalogDetail {
  return {
    canRead: true,
    code: 'AIKB-2026-0001',
    documentCount: 2,
    failedDocumentCount: 0,
    id: 'k1',
    name: '制度知识库',
    readyDocumentCount: 1,
    syncingDocumentCount: 1,
    ...overrides,
  };
}

function catalogDocument(
  overrides: Partial<AiKnowledgeCatalogDocument> = {},
): AiKnowledgeCatalogDocument {
  return {
    canDownloadOriginal: true,
    chunkCount: 8,
    code: 'KBDOC-2026-000001',
    fileName: '员工手册.pdf',
    fileSize: 2048,
    id: 'd1',
    knowledgeId: 'k1',
    status: 'Ready',
    vectorSyncStatus: 'Synced',
    ...overrides,
  };
}

const list = vi.fn();
const detail = vi.fn();
const documents = vi.fn();

function mountBrowser(props: Record<string, unknown> = {}) {
  return mount(AiKnowledgeBrowser, {
    props: {
      api: { detail, documents, list } as never,
      ...props,
    },
  });
}

async function flush() {
  await flushPromises();
  await flushPromises();
}

beforeEach(() => {
  list.mockReset().mockResolvedValue({ rows: [catalogItem()], total: 1 });
  detail.mockReset().mockResolvedValue(catalogDetail());
  documents
    .mockReset()
    .mockResolvedValue({ rows: [catalogDocument()], total: 1 });
  messageMock.error.mockReset();
});

describe('AiKnowledgeBrowser', () => {
  it('无浏览权限时不发请求，只展示权限说明', async () => {
    const wrapper = mountBrowser({ canBrowse: false });
    await flush();

    expect(list).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('ai:knowledge:apply');
  });

  it('加载目录并自动选中首项，联动拉取详情与文档列表', async () => {
    const wrapper = mountBrowser();
    await flush();

    expect(list).toHaveBeenCalledWith({ pageNum: 1, pageSize: 20 }, null);
    expect(detail).toHaveBeenCalledWith('k1');
    expect(documents).toHaveBeenCalledWith('k1', {
      pageNum: 1,
      pageSize: 50,
    });
    expect(wrapper.text()).toContain('制度知识库');
    expect(wrapper.text()).toContain('1 / 2 个文档就绪');
  });

  it('目录加载失败展示错误态，重试重新拉取', async () => {
    list.mockRejectedValueOnce(new Error('目录挂了'));
    const wrapper = mountBrowser();
    await flush();

    expect(wrapper.text()).toContain('目录挂了');

    list.mockResolvedValueOnce({
      rows: [catalogItem({ id: 'k2', name: '第二库' })],
      total: 1,
    });
    const retry = wrapper.find('aside button.ant-btn');
    await retry.trigger('click');
    await flush();

    expect(list).toHaveBeenCalledTimes(2);
    expect(wrapper.text()).toContain('第二库');
  });

  it('文档状态列合并解析与向量状态', async () => {
    documents.mockResolvedValueOnce({
      rows: [
        catalogDocument({
          fileName: '可用.pdf',
          id: 'd1',
          status: 'Ready',
          vectorSyncStatus: 'Synced',
        }),
        catalogDocument({ fileName: '失败.pdf', id: 'd2', status: 'Failed' }),
        catalogDocument({
          fileName: '解析中.pdf',
          id: 'd3',
          status: 'Parsing',
        }),
      ],
      total: 3,
    });
    const wrapper = mountBrowser();
    await flush();

    const text = wrapper.text();
    expect(text).toContain('可用.pdf');
    expect(text).toContain('解析失败');
    expect(text).toContain('解析中');
  });

  it('未授予原文读取能力时只展示「仅浏览」，不出现下载按钮', async () => {
    const readonly = mountBrowser();
    await flush();
    expect(readonly.text()).toContain('仅浏览');
    expect(
      readonly.findAll('button').some((btn) => btn.text() === '下载'),
    ).toBe(false);

    const downloadable = mountBrowser({
      downloadDocument: vi.fn(async () => undefined),
    });
    await flush();
    expect(
      downloadable.findAll('button').some((btn) => btn.text() === '下载'),
    ).toBe(true);
    downloadable.unmount();
    readonly.unmount();
  });

  it('提问入口按「平台 → 权限 → 就绪文档 → 可读」顺序门禁', async () => {
    const noPlatform = mountBrowser();
    await flush();
    expect(
      noPlatform
        .findAll('button')
        .find((btn) => btn.text() === '向本库提问')
        ?.attributes('disabled'),
    ).toBeDefined();

    const denied = mountBrowser({
      canChat: false,
      chatPlatform: { openCitationSource: vi.fn() },
    });
    await flush();
    expect(
      denied
        .findAll('button')
        .find((btn) => btn.text() === '向本库提问')
        ?.attributes('disabled'),
    ).toBeDefined();

    detail.mockResolvedValueOnce(catalogDetail({ readyDocumentCount: 0 }));
    const empty = mountBrowser({
      chatPlatform: { openCitationSource: vi.fn() },
    });
    await flush();
    expect(
      empty
        .findAll('button')
        .find((btn) => btn.text() === '向本库提问')
        ?.attributes('disabled'),
    ).toBeDefined();

    const usable = mountBrowser({
      chatPlatform: { openCitationSource: vi.fn() },
    });
    await flush();
    const ask = usable
      .findAll('button')
      .find((btn) => btn.text() === '向本库提问');
    expect(ask?.attributes('disabled')).toBeUndefined();
    await ask?.trigger('click');
    expect(document.body.textContent).toContain('向「制度知识库」提问');

    for (const wrapper of [noPlatform, denied, empty, usable]) {
      wrapper.unmount();
    }
  });

  it('引用回跳目标库不在首页时补位并优先选中目标库', async () => {
    list.mockResolvedValueOnce({
      rows: [catalogItem({ id: 'k1', name: '普通库' })],
      total: 2,
    });
    detail.mockImplementation(async (id: string) =>
      id === 'k2'
        ? catalogDetail({ id: 'k2', name: '目标库' })
        : catalogDetail(),
    );
    const wrapper = mountBrowser({ focusKnowledgeId: 'k2' });
    await flush();

    expect(detail).toHaveBeenCalledWith('k2');
    expect(documents).toHaveBeenCalledWith('k2', {
      pageNum: 1,
      pageSize: 50,
    });
    expect(wrapper.text()).toContain('目标库');
    wrapper.unmount();
  });

  it('引用回跳目标文档不在首页时翻页定位，且最多翻 10 页', async () => {
    const target = catalogDocument({ fileName: '目标.pdf', id: 'd2' });
    documents.mockImplementation(
      async (_k: string, query: { pageNum: number; pageSize: number }) => {
        if (query.pageNum === 1) {
          return { rows: [catalogDocument()], total: 600 };
        }
        if (query.pageNum === 2) {
          return { rows: [target], total: 600 };
        }
        return { rows: [], total: 600 };
      },
    );
    const wrapper = mountBrowser({ focusDocumentId: 'd2' });
    await flush();

    expect(documents).toHaveBeenCalledWith('k1', {
      pageNum: 2,
      pageSize: 50,
    });
    expect(wrapper.text()).toContain('目标.pdf');
    wrapper.unmount();

    documents.mockReset();
    documents.mockImplementation(
      async (_k: string, query: { pageNum: number; pageSize: number }) => ({
        rows: [catalogDocument({ id: 'd1' })],
        total: 5000,
        pageNum: query.pageNum,
      }),
    );
    const bounded = mountBrowser({ focusDocumentId: 'missing' });
    await flush();
    const pages = documents.mock.calls.map(
      (call) => (call[1] as { pageNum: number }).pageNum,
    );
    expect(pages).toEqual([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
    bounded.unmount();
  });

  it('搜索输入防抖 300ms 后触发一次请求，清空时立即重载', async () => {
    vi.useFakeTimers();
    try {
      const wrapper = mountBrowser();
      await flush();
      expect(list).toHaveBeenCalledTimes(1);

      const input = wrapper.find('aside input');
      await input.setValue('制');
      await input.setValue('制度');
      await flush();
      expect(list).toHaveBeenCalledTimes(1);

      await vi.advanceTimersByTimeAsync(299);
      await flush();
      expect(list).toHaveBeenCalledTimes(1);

      await vi.advanceTimersByTimeAsync(1);
      await flush();
      expect(list).toHaveBeenCalledTimes(2);
      expect(list).toHaveBeenLastCalledWith(
        { pageNum: 1, pageSize: 20 },
        '制度',
      );

      await input.setValue('');
      await flush();
      expect(list).toHaveBeenCalledTimes(3);
      expect(list).toHaveBeenLastCalledWith({ pageNum: 1, pageSize: 20 }, null);
      wrapper.unmount();
    } finally {
      vi.useRealTimers();
    }
  });

  it('加载更多按 id 去重，不出现重复知识库项', async () => {
    list.mockResolvedValueOnce({
      rows: [catalogItem({ id: 'k1', name: '第一库' })],
      total: 2,
    });
    list.mockResolvedValueOnce({
      rows: [
        catalogItem({ id: 'k1', name: '第一库' }),
        catalogItem({ id: 'k2', name: '第二库' }),
      ],
      total: 2,
    });
    const wrapper = mountBrowser();
    await flush();

    const more = wrapper
      .findAll('button')
      .find((btn) => btn.text().startsWith('加载更多'));
    await more?.trigger('click');
    await flush();

    expect(list).toHaveBeenLastCalledWith({ pageNum: 2, pageSize: 20 }, null);
    expect(
      wrapper
        .findAll('aside button')
        .filter((btn) => btn.text().includes('第二库')),
    ).toHaveLength(1);
    expect(wrapper.text()).not.toContain('加载更多');
    wrapper.unmount();
  });

  it('原文下载失败时给出错误提示并恢复可重试状态', async () => {
    const downloadDocument = vi
      .fn()
      .mockRejectedValueOnce(new Error('下载炸了'))
      .mockResolvedValueOnce(undefined);
    const wrapper = mountBrowser({ downloadDocument });
    await flush();

    const findDownload = () =>
      wrapper.findAll('button').find((btn) => btn.text() === '下载');
    await findDownload()?.trigger('click');
    await flush();

    expect(messageMock.error).toHaveBeenCalledWith('下载炸了');
    expect(findDownload()?.attributes('loading')).toBeUndefined();

    await findDownload()?.trigger('click');
    await flush();
    expect(downloadDocument).toHaveBeenCalledTimes(2);
    wrapper.unmount();
  });
});
