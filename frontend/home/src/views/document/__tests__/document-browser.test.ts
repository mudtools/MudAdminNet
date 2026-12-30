import { flushPromises, mount } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';

import * as antdvNext from 'antdv-next';
import { createPinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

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
        home: {
          document: {
            browser: { searchPlaceholder: '输入关键字' },
          },
        },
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
  documentRemove: vi.fn(),
  documentUpdate: vi.fn(),
  documentUpload: vi.fn(),
}));

const spies = vi.hoisted(() => ({
  confirm: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('@/api/document', () => ({ documentApi: api }));

beforeEach(() => {
  vi.clearAllMocks();
  api.documentPolicy.mockResolvedValue({
    allowedExtensions: ['pdf'],
    batchOperationMaxCount: 50,
    maxUploadBytes: '104857600',
    recycleRetentionDays: 30,
    shareDefaultExpireDays: 7,
    shareMaxExpireDays: 365,
  });
  api.documentCategoryTree.mockResolvedValue([]);
  api.documentList.mockResolvedValue({ rows: [], total: 0 });
  api.documentRemove.mockResolvedValue(undefined);
  api.documentUpdate.mockResolvedValue(undefined);
  api.documentUpload.mockResolvedValue(undefined);
  vi.spyOn(antdvNext.Modal, 'confirm').mockImplementation(spies.confirm);
  vi.spyOn(antdvNext.message, 'warning').mockImplementation(spies.warning);
});

afterEach(() => {
  vi.restoreAllMocks();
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
        components: { AButton: antdvNext.Button },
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
        components: { AButton: antdvNext.Button },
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

  it('删除确认后调用移除接口并回刷列表', async () => {
    api.documentList.mockResolvedValue({
      rows: [
        {
          allowedActions: ['delete', 'download', 'view'],
          categoryId: '1',
          code: 'DOC-1',
          contentType: 'application/pdf',
          createTime: '2026-01-01T00:00:00Z',
          favorite: false,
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
    const wrapper = mount(DocumentBrowser, {
      props: {
        canUpload: false,
        description: '全部文档',
        scope: 'all',
        title: '全部文档',
      },
      global: {
        components: { AButton: antdvNext.Button },
        plugins: [createPinia(), i18n],
        stubs: {
          DocumentPreviewModal: true,
          DocumentShareModal: true,
        },
      },
    });
    await flushPromises();

    const deleteButton = wrapper
      .findAll('button')
      .find((button) => button.find('.anticon-delete').exists());
    if (!deleteButton) throw new Error('未找到删除按钮');
    await deleteButton.trigger('click');
    await flushPromises();

    const config = spies.confirm.mock.calls[0]?.[0] as {
      onOk: () => Promise<void>;
    };
    await config.onOk();
    await flushPromises();

    expect(api.documentRemove).toHaveBeenCalledWith(['1']);
    expect(api.documentList).toHaveBeenCalledTimes(2);
  });

  it('关键词搜索按 trim 后的关键字从第一页拉取', async () => {
    const wrapper = mount(DocumentBrowser, {
      props: {
        canUpload: false,
        description: '全部文档',
        scope: 'all',
        title: '全部文档',
      },
      global: {
        components: { AButton: antdvNext.Button },
        plugins: [createPinia(), i18n],
        stubs: {
          DocumentPreviewModal: true,
          DocumentShareModal: true,
        },
      },
    });
    await flushPromises();

    const keywordInput = wrapper
      .findAll('input')
      .find((input) => input.attributes('placeholder')?.includes('关键字'));
    if (!keywordInput) throw new Error('未找到关键词输入框');
    await keywordInput.setValue('  合同  ');
    const searchButton = wrapper
      .findAll('button')
      .find((button) => button.text().replace(/\s+/g, '').includes('查询'));
    if (!searchButton) throw new Error('未找到查询按钮');
    await searchButton.trigger('click');
    await flushPromises();

    expect(api.documentList).toHaveBeenLastCalledWith(
      expect.objectContaining({ keyword: '合同', pageNum: 1 }),
    );
  });

  it('上传扩展名不受支持的文件时提示且不调用上传接口', async () => {
    const wrapper = mount(DocumentBrowser, {
      props: {
        canUpload: true,
        description: '全部文档',
        scope: 'all',
        title: '全部文档',
      },
      global: {
        components: { AButton: antdvNext.Button },
        plugins: [createPinia(), i18n],
        stubs: {
          DocumentPreviewModal: true,
          DocumentShareModal: true,
        },
      },
    });
    await flushPromises();

    const fileInput = wrapper.find('input[type="file"]');
    const txt = new File(['secret'], '凭据.txt', { type: 'text/plain' });
    Object.defineProperty(fileInput.element, 'files', {
      configurable: true,
      value: [txt],
    });
    await fileInput.trigger('change');
    await flushPromises();

    expect(spies.warning).toHaveBeenCalledWith(expect.any(String));
    expect(api.documentUpload).not.toHaveBeenCalled();
    expect(api.documentList).toHaveBeenCalledTimes(1);
  });

  it('上传空文件时提示且不调用上传接口', async () => {
    const wrapper = mount(DocumentBrowser, {
      props: {
        canUpload: true,
        description: '全部文档',
        scope: 'all',
        title: '全部文档',
      },
      global: {
        components: { AButton: antdvNext.Button },
        plugins: [createPinia(), i18n],
        stubs: {
          DocumentPreviewModal: true,
          DocumentShareModal: true,
        },
      },
    });
    await flushPromises();

    const fileInput = wrapper.find('input[type="file"]');
    const empty = new File([], '空.pdf', { type: 'application/pdf' });
    Object.defineProperty(fileInput.element, 'files', {
      configurable: true,
      value: [empty],
    });
    await fileInput.trigger('change');
    await flushPromises();

    expect(spies.warning).toHaveBeenCalledWith(expect.any(String));
    expect(api.documentUpload).not.toHaveBeenCalled();
  });

  it('缺少扩展名的同名文件按不支持类型拦截', async () => {
    const wrapper = mount(DocumentBrowser, {
      props: {
        canUpload: true,
        description: '全部文档',
        scope: 'all',
        title: '全部文档',
      },
      global: {
        components: { AButton: antdvNext.Button },
        plugins: [createPinia(), i18n],
        stubs: {
          DocumentPreviewModal: true,
          DocumentShareModal: true,
        },
      },
    });
    await flushPromises();

    const fileInput = wrapper.find('input[type="file"]');
    const noSuffix = new File(['内容'], '凭据', { type: 'application/pdf' });
    Object.defineProperty(fileInput.element, 'files', {
      configurable: true,
      value: [noSuffix],
    });
    await fileInput.trigger('change');
    await flushPromises();

    expect(spies.warning).toHaveBeenCalledWith(expect.any(String));
    expect(api.documentUpload).not.toHaveBeenCalled();
  });
});
