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

const download = vi.hoisted(() => ({ downloadFileFromBlob: vi.fn() }));

vi.mock('@/api/document', () => api);
vi.mock('@/utils/download', () => download);
vi.mock('@mud/ui/adapter', async () => {
  const { h: render } = await import('vue');
  return {
    VbenCountToAnimator: {
      props: ['endVal', 'duration', 'transition'],
      setup: (props: any) => () => render('span', String(props.endVal)),
    },
  };
});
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
            slots.title
              ? render('div', slots.title())
              : props.title
                ? render('h3', props.title)
                : null,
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
        return () => {
          const rows = props.dataSource ?? [];
          if (rows.length === 0) {
            return render('div', { class: 'table-empty' }, [
              slots.empty ? slots.empty() : null,
            ]);
          }
          return render(
            'div',
            rows.map((record: any, rowIndex: number) =>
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
        };
      },
    },
    Segmented: {
      props: ['value', 'options'],
      emits: ['update:value', 'change'],
      setup(props: any, { emit }: any) {
        return () =>
          render(
            'div',
            { class: 'segmented' },
            (props.options ?? []).map((option: any) =>
              render(
                'button',
                {
                  class: 'seg-option',
                  'data-value': option.value,
                  onClick: () => {
                    emit('update:value', option.value);
                    emit('change', option.value);
                  },
                },
                option.label,
              ),
            ),
          );
      },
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

  it('类型/分类分布走全量口径（不传时间区间）', async () => {
    const wrapper = mount(ReportPage);
    await flushPromises();

    expect(wrapper.text()).toContain('数据总览');
    expect(wrapper.text()).toContain('文档结构');
    expect(api.documentReportByType).toHaveBeenCalledWith();
    expect(api.documentReportByCategory).toHaveBeenCalledWith();
    expect(api.documentReportOverview).toHaveBeenCalledWith(
      expect.objectContaining({
        beginTime: expect.any(String),
        endTime: expect.any(String),
      }),
    );
  });

  it('趋势全为零时展示空态', async () => {
    api.documentReportTrend.mockResolvedValue([
      { accessCount: 0, date: '2026-01-01', uploadCount: 0 },
      { accessCount: 0, date: '2026-01-02', uploadCount: 0 },
    ]);
    const wrapper = mount(ReportPage);
    await flushPromises();

    expect(wrapper.text()).toContain('暂无趋势数据');
  });

  it('有趋势数据时不展示空态', async () => {
    const wrapper = mount(ReportPage);
    await flushPromises();

    expect(wrapper.text()).not.toContain('暂无趋势数据');
  });

  it('今日档隐藏区间卡并提示切换区间查看趋势', async () => {
    const wrapper = mount(ReportPage);
    await flushPromises();

    const todayBtn = wrapper
      .findAll('.seg-option')
      .find((node) => node.attributes('data-value') === 'today');
    await todayBtn?.trigger('click');
    await flushPromises();

    expect(wrapper.text()).toContain('今日为单日范围');
    expect(wrapper.text()).not.toContain('区间上传');
  });

  it('切到自定义但未选日期时不发起额外请求并提示', async () => {
    const wrapper = mount(ReportPage);
    await flushPromises();
    const initialOverviewCalls = api.documentReportOverview.mock.calls.length;

    const customBtn = wrapper
      .findAll('.seg-option')
      .find((node) => node.attributes('data-value') === 'custom');
    await customBtn?.trigger('click');
    await flushPromises();

    expect(wrapper.text()).toContain('请选择自定义时间范围');
    expect(api.documentReportOverview.mock.calls.length).toBe(
      initialOverviewCalls,
    );
  });

  it('接口异常时展示错误提示', async () => {
    api.documentReportOverview.mockRejectedValue(new Error('统计炸了'));
    const wrapper = mount(ReportPage);
    await flushPromises();

    expect(wrapper.text()).toContain('统计炸了');
  });

  it('明细表正确格式化体积与扩展名', async () => {
    const wrapper = mount(ReportPage);
    await flushPromises();

    expect(wrapper.text()).toContain('.pdf');
    expect(wrapper.text()).toContain('1.0 KB');
  });

  it('导出类型统计走全量（不传区间）并触发下载', async () => {
    api.documentReportByTypeExport.mockResolvedValue(new Blob(['x']));
    const wrapper = mount(ReportPage);
    await flushPromises();

    const exportBtn = wrapper
      .findAll('button')
      .find((node) => node.text().includes('导出类型统计（全部）'));
    await exportBtn?.trigger('click');
    await flushPromises();

    expect(api.documentReportByTypeExport).toHaveBeenCalledWith();
    expect(download.downloadFileFromBlob).toHaveBeenCalled();
  });

  it('连续切换区间时只采纳最后一次响应', async () => {
    const wrapper = mount(ReportPage);
    await flushPromises();

    let resolveSlow!: (value: Record<string, unknown>) => void;
    const slow = new Promise<Record<string, unknown>>((resolve) => {
      resolveSlow = resolve;
    });
    api.documentReportOverview.mockReturnValueOnce(slow).mockReturnValueOnce(
      Promise.resolve({
        accessCount: 1,
        activeShareCount: 0,
        documentCount: 99,
        recycleCount: 0,
        todayAccessCount: 0,
        todayUploadCount: 0,
        totalSize: '1',
        uploadCount: 0,
      }),
    );

    await wrapper
      .findAll('.seg-option')
      .find((node) => node.attributes('data-value') === '30')
      ?.trigger('click');
    await wrapper
      .findAll('.seg-option')
      .find((node) => node.attributes('data-value') === '7')
      ?.trigger('click');
    await flushPromises();

    expect(wrapper.text()).toContain('99');

    // 较早的「近 30 天」响应返回后不得覆盖较新的「近 7 天」数据
    resolveSlow({
      accessCount: 1,
      activeShareCount: 0,
      documentCount: 1,
      recycleCount: 0,
      todayAccessCount: 0,
      todayUploadCount: 0,
      totalSize: '1',
      uploadCount: 0,
    });
    await flushPromises();

    expect(wrapper.text()).toContain('99');
  });
});
