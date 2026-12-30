import { flushPromises, mount } from '@vue/test-utils';

import { localeRuntime } from '@/locales';
import { Button as AButton } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentRecycle from '../recycle/index.vue';

// 真实 antdv 组件在并发门禁下挂载较慢，单独放宽当前文件的用例超时。
vi.setConfig({ testTimeout: 20_000 });

const mocks = vi.hoisted(() => ({
  modalConfirm: vi.fn(),
}));

vi.mock('antdv-next', async (importOriginal) => {
  const actual = await importOriginal<typeof import('antdv-next')>();
  return { ...actual, Modal: { confirm: mocks.modalConfirm } };
});

/** SearchForm 依赖 vue-i18n 与全局 AButton，测试环境复用已加载完整语言包的实例 */
const { i18n } = localeRuntime;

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
  api.documentRecycleRestore.mockResolvedValue(undefined);
  api.documentRecyclePurge.mockResolvedValue(undefined);
  api.documentRecycleClear.mockResolvedValue(2);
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

  it('恢复单篇后按列表接口回刷', async () => {
    const wrapper = mount(DocumentRecycle, {
      global: { components: { AButton }, plugins: [i18n] },
    });
    await flushPromises();

    const restoreButton = wrapper
      .findAll('button')
      .find((button) => button.find('.anticon-undo').exists());
    if (!restoreButton) throw new Error('未找到恢复按钮');
    await restoreButton.trigger('click');
    await flushPromises();

    expect(mocks.modalConfirm).toHaveBeenCalledTimes(1);
    const config = mocks.modalConfirm.mock.calls[0]?.[0] as {
      onOk: () => Promise<void>;
    };
    await config.onOk();
    await flushPromises();

    expect(api.documentRecycleRestore).toHaveBeenCalledWith(['1']);
    expect(api.documentRecycleList).toHaveBeenCalledTimes(2);
  });

  it('彻底删除走危险确认并调用 purge', async () => {
    const wrapper = mount(DocumentRecycle, {
      global: { components: { AButton }, plugins: [i18n] },
    });
    await flushPromises();

    const purgeButton = wrapper
      .findAll('button')
      .find((button) => button.find('.anticon-delete').exists());
    if (!purgeButton) throw new Error('未找到彻底删除按钮');
    await purgeButton.trigger('click');
    await flushPromises();

    const config = mocks.modalConfirm.mock.calls[0]?.[0] as {
      okType?: string;
      onOk: () => Promise<void>;
    };
    expect(config.okType).toBe('danger');
    await config.onOk();
    await flushPromises();

    expect(api.documentRecyclePurge).toHaveBeenCalledWith(['1']);
    expect(api.documentRecycleList).toHaveBeenCalledTimes(2);
  });

  it('清空回收站调用批量清空并按计数提示', async () => {
    const wrapper = mount(DocumentRecycle, {
      global: { components: { AButton }, plugins: [i18n] },
    });
    await flushPromises();

    const clearButton = wrapper
      .findAll('button')
      .find((button) => button.text().includes('清空'));
    if (!clearButton) throw new Error('未找到清空按钮');
    await clearButton.trigger('click');
    await flushPromises();

    const config = mocks.modalConfirm.mock.calls[0]?.[0] as {
      onOk: () => Promise<void>;
    };
    await config.onOk();
    await flushPromises();

    expect(api.documentRecycleClear).toHaveBeenCalled();
    expect(api.documentRecycleList).toHaveBeenLastCalledWith(
      expect.objectContaining({ pageNum: 1 }),
    );
  });
});
