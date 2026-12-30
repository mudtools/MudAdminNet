import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { toDayRangeParam } from '@mud/foundation';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import AccessLogPage from '../index.vue';

const api = vi.hoisted(() => ({
  documentAccessLogExport: vi.fn(),
  documentAccessLogList: vi.fn(),
}));

/** 页面通过 useTableQuery 拿到表格引用与 reload，测试据此驱动断言 */
const tableRefs: any[] = [];
const reloads: any[] = [];

vi.mock('@/api/document', () => api);
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));
vi.mock('@/utils/download', () => ({ downloadFileFromBlob: vi.fn() }));
vi.mock('@/utils/render', () => ({
  renderDict: (value?: null | string) => value ?? '',
}));
vi.mock('@/views/document/shared', () => ({
  errorMessage: (error: unknown, fallback: string) =>
    error instanceof Error && error.message ? error.message : fallback,
}));
vi.mock('@/components/vxe-table', () => ({
  // 直接透传表单值，让查询参数映射可被断言
  resolveQueryFormValues: async (_ref: unknown, values: unknown) =>
    values ?? {},
  useTableQuery: (_searchRef: unknown, tableRef: unknown) => {
    tableRefs.push(tableRef);
    const reload = vi.fn();
    reloads.push(reload);
    return { query: vi.fn(), reload };
  },
  withDefaultVxeGridOptions: (options: any) => options,
}));
vi.mock('vxe-table', async () => {
  const { VxeGridStub } = await import('../../__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});
vi.mock('../access-log-search.vue', () => ({
  default: {
    name: 'AccessLogSearch',
    emits: ['reset', 'submit'],
    setup: (_: unknown, { slots, expose }: any) => {
      expose({ getValues: () => ({}) });
      return () => h('div', slots.toolbar?.());
    },
  },
}));
vi.mock('@/components', () => ({
  Page: {
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        h('main', slots.default?.()),
  },
  useVbenModal: () => [{ template: '<div />' }, {}],
}));
vi.mock('antdv-next', async () => {
  const { h: render } = await import('vue');
  return {
    Button: {
      props: ['danger', 'disabled', 'loading', 'size', 'type'],
      emits: ['click'],
      setup:
        (props: any, { emit, slots }: any) =>
        () =>
          render(
            'button',
            { disabled: props.disabled, onClick: () => emit('click') },
            slots.default?.(),
          ),
    },
    Empty: {
      props: ['description'],
      setup: (props: any) => () =>
        render('div', { class: 'empty' }, props.description),
    },
    message: { error: vi.fn(), success: vi.fn() },
    Spin: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
  };
});

const row = {
  action: 'Download',
  createTime: '2026-01-01T00:00:00Z',
  documentId: '9007199254740993',
  documentName: '文档一',
  id: '1',
  userId: '42',
  userName: '管理员',
  userAgent: 'Chrome',
};

beforeEach(() => {
  vi.clearAllMocks();
  tableRefs.length = 0;
  reloads.length = 0;
  api.documentAccessLogList.mockResolvedValue({ rows: [row], total: 1 });
  api.documentAccessLogExport.mockResolvedValue(new Blob(['csv']));
});

describe('访问日志页', () => {
  it('搜索提交把表单值交给 reload（代理查询）', async () => {
    const wrapper = mount(AccessLogPage);
    await flushPromises();

    const payload = {
      action: 'Download',
      documentId: ' 9007199254740993 ',
      range: [new Date('2026-01-01T00:00:00'), new Date('2026-01-03T00:00:00')],
      userId: ' 42 ',
    };
    await wrapper
      .findComponent({ name: 'AccessLogSearch' })
      .vm.$emit('submit', payload);
    await flushPromises();

    expect(reloads.at(-1)).toHaveBeenCalledWith(payload);
    wrapper.unmount();
  });

  it('查询参数：ID 去空白、日期拆半开区间', async () => {
    const wrapper = mount(AccessLogPage);
    await flushPromises();

    const table = tableRefs.at(-1)?.value as any;
    const range: [Date, Date] = [
      new Date('2026-01-01T00:00:00'),
      new Date('2026-01-03T00:00:00'),
    ];
    await table.commitProxy('reload', {
      action: 'Download',
      documentId: ' 9007199254740993 ',
      range,
      userId: ' 42 ',
    });
    await flushPromises();

    const expected = toDayRangeParam(range);
    expect(api.documentAccessLogList).toHaveBeenLastCalledWith({
      action: 'Download',
      beginTime: expected.beginTime,
      documentId: '9007199254740993',
      endTime: expected.endTime,
      pageNum: 1,
      pageSize: 10,
      userId: '42',
    });
    wrapper.unmount();
  });

  it('导出调用独立端点并下载文件', async () => {
    const wrapper = mount(AccessLogPage);
    await flushPromises();

    const exportButton = wrapper
      .findAll('button')
      .find((item) => item.text().includes('导出'));
    if (exportButton) {
      await exportButton.trigger('click');
    }
    await flushPromises();

    expect(api.documentAccessLogExport).toHaveBeenCalledWith(
      expect.objectContaining({ pageNum: 1, pageSize: 10_000 }),
    );
    wrapper.unmount();
  });

  it('列表查询失败时返回空结果并清空旧行', async () => {
    const wrapper = mount(AccessLogPage);
    await flushPromises();

    api.documentAccessLogList.mockRejectedValueOnce(new Error('boom'));
    const table = tableRefs.at(-1)?.value as any;
    await expect(table.commitProxy('reload')).resolves.toBeUndefined();
    await flushPromises();

    expect(wrapper.text()).not.toContain('管理员');
    wrapper.unmount();
  });

  it('无列表权限渲染空态提示', async () => {
    vi.doMock('@/components/access', () => ({
      useAccess: () => ({ hasAccessByCodes: () => false }),
    }));
    vi.resetModules();
    const { default: PageWithoutAccess } = await import('../index.vue');
    const wrapper = mount(PageWithoutAccess);
    await flushPromises();

    expect(wrapper.find('.empty').exists()).toBe(true);
    wrapper.unmount();
    vi.doUnmock('@/components/access');
  });
});
