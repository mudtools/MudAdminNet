import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { useDocumentCategories } from '@/views/document/use-document-categories';
import { createPinia, setActivePinia } from 'pinia';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import documentShareModal from '../../list/document-share-modal.vue';
import SharePage from '../index.vue';

const api = vi.hoisted(() => ({
  documentCategoryTree: vi.fn(),
  documentPolicy: vi.fn(),
  documentShareCancel: vi.fn(),
  documentShareList: vi.fn(),
  documentShareRemove: vi.fn(),
  documentShareRenew: vi.fn(),
}));

const access = vi.hoisted(() => ({ allowed: true }));

const modals = vi.hoisted(() => ({
  instances:
    [] as import('../../__tests__/vben-modal-stub').VbenModalInstanceStub[],
}));

vi.mock('@/api/document', () => api);
// 选择器数据源的 barrel 会带入用户/知识库接口，页面测试不关心它们，用替身避免拉起 runtime
vi.mock('@/api/system/user', () => ({
  getDeptTree: vi.fn(),
  userList: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => ({ aiKnowledgeList: vi.fn() }));
// 字典链路依赖运行时网络，页面测试只关心调用点，统一用空选项替身
vi.mock('@/utils/dict', () => ({
  getDictOptions: () => [],
  isDictLoading: () => false,
}));
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => access.allowed }),
}));
vi.mock('@/components/table', async () => {
  const { h: render } = await import('vue');
  return {
    SearchForm: {
      setup: (_: unknown, { slots, expose }: any) => {
        expose({ getValues: () => ({}), resetFields: () => {} });
        return () => render('div', slots.toolbar?.());
      },
    },
  };
});
vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: async () => ({}),
  useTableQuery: (_ref: any, tableRef: any, onCompleted?: () => void) => ({
    query: async () => {
      await tableRef.value?.commitProxy('query');
      onCompleted?.();
    },
    reload: async () => {
      await tableRef.value?.commitProxy('reload');
      onCompleted?.();
    },
  }),
  withDefaultVxeGridOptions: (options: any) => options,
}));
vi.mock('vxe-table', async () => {
  const { VxeGridStub } = await import('../../__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});
vi.mock('@mud/foundation', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/foundation')>();
  return {
    ...actual,
    FORM_LABEL_COL: {},
    formatDateTime: (value?: string) => value || '',
  };
});
vi.mock('@/components', async () => {
  const { createVbenModalStub } =
    await import('../../__tests__/vben-modal-stub');
  return {
    Page: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('main', slots.default?.()),
    },
    useVbenModal: createVbenModalStub(modals.instances),
  };
});
vi.mock('antdv-next', async () => {
  const { h: render } = await import('vue');
  const Button = {
    props: ['danger', 'disabled', 'loading', 'size', 'type'],
    emits: ['click'],
    setup(props: any, { emit, slots }: any) {
      return () =>
        render(
          'button',
          { disabled: props.disabled, onClick: () => emit('click') },
          slots.default?.(),
        );
    },
  };
  return {
    Alert: {
      props: ['message'],
      setup: (props: any) => () => render('div', props.message),
    },
    Button,
    Empty: {
      props: ['description'],
      setup: (props: any) => () => render('div', props.description),
    },
    Form: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
    FormItem: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
    Input: {
      props: ['value'],
      setup: () => () => render('input'),
    },
    message: { error: vi.fn(), success: vi.fn() },
    Checkbox: {
      props: ['checked'],
      emits: ['update:checked'],
      setup: () => () => render('label'),
    },
    InputNumber: {
      props: ['max', 'min', 'value'],
      emits: ['update:value'],
      setup: (props: any) => () =>
        render('input', { 'data-max': props.max, 'data-min': props.min }),
    },
    Modal: Object.assign(
      {
        props: ['open', 'title'],
        emits: ['ok', 'update:open'],
        setup:
          (_props: any, { emit, slots }: any) =>
          () =>
            render('div', [
              slots.default?.(),
              render(
                'button',
                { class: 'modal-ok', onClick: () => emit('ok') },
                'ok',
              ),
            ]),
      },
      { success: vi.fn() },
    ),
    Popconfirm: {
      props: ['title'],
      emits: ['confirm'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          render('div', [
            slots.default?.(),
            render(
              'button',
              { onClick: () => emit('confirm') },
              `confirm:${props.title}`,
            ),
          ]);
      },
    },
    Select: {
      props: ['value', 'options'],
      setup: () => () => render('div'),
    },
    Space: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
    Spin: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
    Table: {
      props: ['columns', 'dataSource'],
      setup(props: any, { slots }: any) {
        return () =>
          render(
            'div',
            (props.dataSource ?? []).map((record: any, rowIndex: number) =>
              render(
                'div',
                { class: 'row', 'data-row': rowIndex },
                (props.columns ?? []).map((column: any) =>
                  render('span', slots.bodyCell?.({ column, record }) ?? null),
                ),
              ),
            ),
          );
      },
    },
    Tag: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('em', slots.default?.()),
    },
    TreeSelect: {
      props: ['value', 'treeData'],
      setup: () => () => render('div'),
    },
  };
});

const activeShare = {
  categoryId: '1',
  categoryName: '制度',
  createByName: '管理员',
  createTime: '2026-01-01T00:00:00Z',
  documentId: '10',
  documentName: '员工手册',
  expireTime: '2099-01-01T00:00:00Z',
  hasPassword: true,
  id: '5',
  isCancelled: false,
  isExhausted: false,
  isExpired: false,
  shareCode: 'abcdefghijklmnopqrstuv',
  version: 7,
  visitCount: '2',
};

beforeEach(() => {
  setActivePinia(createPinia());
  vi.clearAllMocks();
  useDocumentCategories().invalidate();
  modals.instances.length = 0;
  access.allowed = true;
  api.documentCategoryTree.mockResolvedValue([]);
  api.documentPolicy.mockResolvedValue({
    shareDefaultExpireDays: 7,
    shareMaxExpireDays: 30,
  });
  api.documentShareList.mockResolvedValue({ rows: [activeShare], total: 1 });
});

function findModalApi(component: unknown) {
  const instance = modals.instances.find(
    (item) => item.options.connectedComponent === component,
  );
  if (!instance) {
    throw new Error('未找到对应弹窗');
  }
  return instance.api;
}

describe('文档分享管理页', () => {
  it('分享码脱敏展示且有效期按状态列计算', async () => {
    const wrapper = mount(SharePage);
    await flushPromises();

    expect(wrapper.text()).toContain('abcd****stuv');
    expect(wrapper.text()).not.toContain('abcdefghijklmnopqrstuv');
    expect(wrapper.text()).toContain('有效');
    expect(wrapper.text()).toContain('已设置');
    expect(wrapper.text()).toContain('2');
  });

  it('已过期分享不展示取消入口', async () => {
    api.documentShareList.mockResolvedValue({
      rows: [{ ...activeShare, expireTime: '2000-01-01T00:00:00Z' }],
      total: 1,
    });
    const wrapper = mount(SharePage);
    await flushPromises();

    expect(wrapper.text()).toContain('已过期');
    expect(
      wrapper
        .findAll('button')
        .some((button) => button.text().startsWith('confirm:取消后匿名链接')),
    ).toBe(false);
  });

  it('取消分享携带版本号调用后端', async () => {
    api.documentShareCancel.mockResolvedValue(undefined);
    const wrapper = mount(SharePage);
    await flushPromises();

    const confirm = wrapper
      .findAll('button')
      .find((button) => button.text().startsWith('confirm:取消后匿名链接'));
    expect(confirm).toBeDefined();
    await confirm?.trigger('click');
    await flushPromises();

    expect(api.documentShareCancel).toHaveBeenCalledWith('5', 7);
    expect(api.documentShareList).toHaveBeenCalledTimes(2);
  });

  it('新建分享按钮以空数据打开自选模式弹窗', async () => {
    const wrapper = mount(SharePage);
    await flushPromises();

    const button = wrapper
      .findAll('button')
      .find((item) => item.text() === '新建分享');
    expect(button).toBeDefined();
    await button?.trigger('click');

    const modalApi = findModalApi(documentShareModal);
    expect(modalApi.setData).toHaveBeenCalledWith({});
    expect(modalApi.open).toHaveBeenCalledTimes(1);
  });

  it('无创建权限时不展示新建分享按钮', async () => {
    access.allowed = false;
    const wrapper = mount(SharePage);
    await flushPromises();

    expect(
      wrapper.findAll('button').some((item) => item.text() === '新建分享'),
    ).toBe(false);
  });

  it('空列表展示空态引导与新建按钮', async () => {
    api.documentShareList.mockResolvedValue({ rows: [], total: 0 });
    const wrapper = mount(SharePage);
    await flushPromises();

    expect(wrapper.text()).toContain('暂无分享记录，去创建第一个分享吧');
    expect(
      wrapper.findAll('button').some((item) => item.text() === '新建分享'),
    ).toBe(true);
  });

  it('续期上限取自文档策略', async () => {
    const wrapper = mount(SharePage);
    await flushPromises();

    expect(wrapper.find('input[data-max]').attributes('data-max')).toBe('30');
  });

  it('续期携带版本号与策略默认天数调用后端', async () => {
    api.documentShareRenew.mockResolvedValue({
      id: '5',
      shareCode: 'abcdefghijklmnopqrstuv',
    });
    const wrapper = mount(SharePage);
    await flushPromises();

    const renew = wrapper
      .findAll('button')
      .find((item) => item.text() === '续期');
    await renew?.trigger('click');
    await flushPromises();
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.documentShareRenew).toHaveBeenCalledWith('5', {
      expireDays: 7,
      regenerateCode: false,
      version: 7,
    });
  });

  it('删除分享调用后端并刷新列表', async () => {
    api.documentShareRemove.mockResolvedValue(undefined);
    const wrapper = mount(SharePage);
    await flushPromises();

    const confirm = wrapper
      .findAll('button')
      .find((item) => item.text().startsWith('confirm:确认删除该分享记录'));
    await confirm?.trigger('click');
    await flushPromises();

    expect(api.documentShareRemove).toHaveBeenCalledWith('5');
    expect(api.documentShareList).toHaveBeenCalledTimes(2);
  });

  it('复制链接写入完整分享码而不是脱敏值', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal('navigator', { clipboard: { writeText } });
    const wrapper = mount(SharePage);
    await flushPromises();

    const copy = wrapper
      .findAll('button')
      .find((item) => item.text() === '复制链接');
    await copy?.trigger('click');
    await flushPromises();

    expect(writeText).toHaveBeenCalledWith(
      expect.stringMatching(/\/s\/abcdefghijklmnopqrstuv$/),
    );
    vi.unstubAllGlobals();
  });
});
