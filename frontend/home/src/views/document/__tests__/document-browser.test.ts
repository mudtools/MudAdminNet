import { flushPromises, mount } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';

import { Button as AButton } from 'antdv-next';
import { createPinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentBrowser from '../components/document-browser.vue';

// 真实 antdv 组件在并发门禁下挂载较慢，单独放宽当前文件的用例超时。
vi.setConfig({ testTimeout: 20_000 });

/** SearchForm 依赖 vue-i18n 与全局 AButton，测试环境补齐最小实现 */
const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: {
    'zh-CN': {
      common: { query: '查询', reset: '重置' },
      pages: {
        common: { collapse: '收起', expand: '展开', keyword: '关键词' },
      },
    },
  },
});

const api = vi.hoisted(() => ({
  documentCategoryTree: vi.fn(),
  documentFavoriteAdd: vi.fn(),
  documentFavoriteRemove: vi.fn(),
  documentList: vi.fn(),
  documentPolicy: vi.fn(),
}));

vi.mock('@/api/document', () => ({ documentApi: api }));

beforeEach(() => {
  vi.clearAllMocks();
  api.documentPolicy.mockResolvedValue({
    allowedExtensions: ['pdf'],
    batchOperationMaxCount: 50,
    maxUploadBytes: '104857600',
    shareDefaultExpireDays: 7,
    shareMaxExpireDays: 365,
  });
  api.documentCategoryTree.mockResolvedValue([]);
  api.documentList.mockResolvedValue({ rows: [], total: 0 });
});

describe('业务端文档浏览', () => {
  it('按 scope 请求列表，切换范围后重新加载', async () => {
    const wrapper = mount(DocumentBrowser, {
      props: {
        description: '我的文档',
        scope: 'mine',
        title: '我的文档',
      },
      global: {
        components: { AButton },
        plugins: [createPinia(), i18n],
        stubs: {
          DocumentPreviewModal: true,
          DocumentShareModal: true,
        },
      },
    });
    await flushPromises();

    expect(api.documentList).toHaveBeenCalledWith(
      expect.objectContaining({ scope: 'mine', pageNum: 1, pageSize: 10 }),
    );

    await wrapper.setProps({ scope: 'favorite' });
    await flushPromises();

    expect(api.documentList).toHaveBeenLastCalledWith(
      expect.objectContaining({ scope: 'favorite' }),
    );
  });

  it('收藏范围点星标时先调用取消收藏再刷新列表', async () => {
    api.documentList.mockResolvedValue({
      rows: [
        {
          allowedActions: ['view'],
          categoryId: '1',
          code: 'DOC-1',
          contentType: 'application/pdf',
          createTime: '2026-01-01T00:00:00Z',
          favorite: true,
          fileSize: '1024',
          fileSuffix: 'pdf',
          id: '1',
          knowledgeImports: [],
          name: '示例.pdf',
          ownerId: '1',
          status: 'Published',
          tagIds: [],
          tags: [],
          updateTime: '2026-01-01T00:00:00Z',
          version: 1,
        },
      ],
      total: 1,
    });
    api.documentFavoriteRemove.mockResolvedValue(true);

    const wrapper = mount(DocumentBrowser, {
      props: {
        canUpload: false,
        description: '我的收藏',
        scope: 'favorite',
        title: '我的收藏',
      },
      global: {
        components: { AButton },
        plugins: [createPinia(), i18n],
        stubs: {
          DocumentPreviewModal: true,
          DocumentShareModal: true,
        },
      },
    });
    await flushPromises();

    const buttons = wrapper.findAll('button');
    const favoriteButton = buttons.find(
      (button) => button.attributes('data-testid') === 'favorite-toggle',
    );
    expect(favoriteButton).toBeDefined();
    await favoriteButton?.trigger('click');
    await flushPromises();

    expect(api.documentFavoriteRemove).toHaveBeenCalledWith('1');
    expect(api.documentList).toHaveBeenCalledTimes(2);
  });
});
