import { flushPromises, mount } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';

import { Button as AButton } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentRecycle from '../recycle/index.vue';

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
  documentRecycleClear: vi.fn(),
  documentRecycleList: vi.fn(),
  documentRecyclePolicy: vi.fn(),
  documentRecyclePurge: vi.fn(),
  documentRecycleRestore: vi.fn(),
}));

vi.mock('@/api/document', () => ({ documentApi: api }));

beforeEach(() => {
  vi.clearAllMocks();
  api.documentRecyclePolicy.mockResolvedValue({ recycleRetentionDays: 30 });
  api.documentRecycleList.mockResolvedValue({
    rows: [
      {
        allowedActions: [],
        categoryId: '1',
        code: 'DOC-1',
        contentType: 'application/pdf',
        createTime: '2026-01-01T00:00:00Z',
        deletedTime: '2026-01-01T00:00:00Z',
        fileSize: '2048',
        fileSuffix: 'pdf',
        id: '1',
        knowledgeImports: [],
        name: '已删除.pdf',
        ownerId: '1',
        status: 'Published',
        tagIds: [],
        tags: [],
        version: 1,
      },
    ],
    total: 1,
  });
});

describe('业务端回收站', () => {
  it('展示保留策略与剩余天数', async () => {
    const wrapper = mount(DocumentRecycle, {
      global: { components: { AButton }, plugins: [i18n] },
    });
    await flushPromises();

    expect(api.documentRecyclePolicy).toHaveBeenCalled();
    expect(wrapper.text()).toContain('回收站文档保留 30 天');
    expect(wrapper.text()).toContain('30 天');
  });
});
