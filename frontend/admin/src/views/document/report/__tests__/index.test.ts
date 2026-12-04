import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ReportPage from '../index.vue';

const api = vi.hoisted(() => ({
  documentReportByCategory: vi.fn(),
  documentReportByCategoryExport: vi.fn(),
  documentReportByType: vi.fn(),
  documentReportByTypeExport: vi.fn(),
  documentReportOverview: vi.fn(),
  documentReportTrend: vi.fn(),
}));

const access = vi.hoisted(() => ({ allowed: true }));

vi.mock('@/api/document', () => api);
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => access.allowed }),
}));
vi.mock('@mud/styles/theme', () => ({
  brandTokens: { chartPalette: ['#1677ff'], primary: '#1677ff' },
}));
vi.mock('@/views/dashboard/analytics/components/base-chart.vue', () => ({
  default: { name: 'BaseChart', props: ['option'], template: '<div />' },
}));
vi.mock('@/components', () => ({
  Page: {
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        h('main', slots.default?.()),
  },
}));
vi.mock('antdv-next', async () => {
  const { h: render } = await import('vue');
  return {
    Alert: {
      props: ['message'],
      setup: (props: any) => () => render('div', props.message),
    },
    Button: {
      props: ['loading'],
      emits: ['click'],
      setup(_props: any, { emit, slots }: any) {
        return () =>
          render('button', { onClick: () => emit('click') }, slots.default?.());
      },
    },
    Card: {
      props: ['title'],
      setup:
        (props: any, { slots }: any) =>
        () =>
          render('div', [
            props.title ? render('h3', props.title) : null,
            slots.default?.(),
          ]),
    },
    Empty: {
      props: ['description'],
      setup: (props: any) => () => render('div', props.description),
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
                  render('span', [
                    slots.bodyCell?.({ column, record }) ?? null,
                    column.dataIndex
                      ? render('i', String(record[column.dataIndex] ?? ''))
                      : null,
                  ]),
                ),
              ),
            ),
          );
      },
    },
    Segmented: {
      props: ['value', 'options'],
      setup: () => () => render('div'),
    },
    DatePicker: {
      RangePicker: {
        props: ['value'],
        setup: () => () => render('div'),
      },
    },
    Space: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
    message: { error: vi.fn(), success: vi.fn() },
  };
});

beforeEach(() => {
  vi.clearAllMocks();
  access.allowed = true;
  api.documentReportOverview.mockResolvedValue({
    accessCount: 4,
    activeShareCount: 3,
    documentCount: 12,
    recycleCount: 1,
    todayAccessCount: 5,
    todayUploadCount: 2,
    totalSize: '2048',
    uploadCount: 6,
  });
  api.documentReportTrend.mockResolvedValue([
    { accessCount: 3, date: '2026-01-01', uploadCount: 2 },
  ]);
  api.documentReportByType.mockResolvedValue([
    { documentCount: 7, fileSuffix: 'pdf', totalSize: '1024' },
  ]);
  api.documentReportByCategory.mockResolvedValue([
    {
      categoryId: '1',
      categoryName: '制度',
      documentCount: 7,
      totalSize: '1024',
    },
  ]);
});

describe('文档统计报表页', () => {
  it('指标卡使用整数与可读体积展示', async () => {
    const wrapper = mount(ReportPage);
    await flushPromises();

    expect(wrapper.text()).toContain('文档总数');
    expect(wrapper.text()).toContain('12');
    expect(wrapper.text()).toContain('2.0 KB');
    expect(wrapper.text()).toContain('5');
    expect(wrapper.text()).toContain('制度');
    expect(wrapper.text()).toContain('区间上传');
    expect(wrapper.text()).toContain('访问趋势');
    expect(api.documentReportTrend).toHaveBeenCalled();
  });

  it('无数据时展示类型与分类空态', async () => {
    api.documentReportByType.mockResolvedValue([]);
    api.documentReportByCategory.mockResolvedValue([]);
    const wrapper = mount(ReportPage);
    await flushPromises();

    expect(wrapper.text()).toContain('暂无类型数据');
    expect(wrapper.text()).toContain('暂无分类数据');
  });

  it('无统计权限时不请求接口并展示空态', async () => {
    access.allowed = false;
    const wrapper = mount(ReportPage);
    await flushPromises();

    expect(api.documentReportOverview).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('无权查看文档统计报表');
  });
});
