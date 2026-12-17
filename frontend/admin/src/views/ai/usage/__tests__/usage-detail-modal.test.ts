import type { AiUsageItem, AiUsageRecord } from '@/api/ai/usage/model';

import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import UsageDetailModal from '../components/usage-detail-modal.vue';

const api = vi.hoisted(() => ({ aiUsageRecords: vi.fn() }));
vi.mock('@/api/ai/usage', () => api);

const gridState = vi.hoisted(() => ({
  options: null as any,
}));

vi.mock('@/components/vxe-table', () => ({
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

const modalState = vi.hoisted(() => ({
  api: null as any,
  options: null as any,
}));

vi.mock('@mud/ui/popup', async () => {
  const { h, ref } = await import('vue');
  return {
    useVbenModal: (options: any) => {
      modalState.options = options;
      const isOpen = ref(false);
      const api = {
        close: () => {
          isOpen.value = false;
          options.onOpenChange?.(false);
        },
        open: () => {
          isOpen.value = true;
          options.onOpenChange?.(true);
        },
      };
      modalState.api = api;
      const BasicModal = {
        name: 'BasicModal',
        props: ['title', 'width'],
        setup(props: any, { slots }: any) {
          return () =>
            isOpen.value
              ? h('section', { class: 'modal' }, [
                  h('header', { class: 'modal-title' }, props.title),
                  slots.default?.(),
                ])
              : null;
        },
      };
      return [BasicModal, api];
    },
  };
});

vi.mock('vxe-table', async () => {
  const { h, ref } = await import('vue');
  const VxeGrid = {
    name: 'VxeGrid',
    inheritAttrs: false,
    setup(_props: any, { attrs, expose, slots }: any) {
      const config = attrs as Record<string, any>;
      gridState.options = config;
      const rows = ref<any[]>([]);
      const total = ref(0);
      const page = {
        currentPage: config.pagerConfig?.currentPage ?? 1,
        pageSize: config.pagerConfig?.pageSize ?? 10,
      };

      async function query() {
        const result = await config.proxyConfig?.ajax?.query?.({
          page: { ...page },
        });
        rows.value = result?.rows ?? [];
        total.value = result?.total ?? 0;
        return result;
      }

      async function commitProxy(code: string) {
        if (code === 'reload') {
          page.currentPage = 1;
        }
        return await query();
      }

      async function nextPage() {
        page.currentPage += 1;
        return await query();
      }

      expose({
        commitProxy,
        getData: () => rows.value,
        nextPage,
      });

      return () =>
        h('div', { class: 'vxe-grid' }, [
          ...(rows.value.length > 0
            ? rows.value.map((row: any) =>
                h(
                  'div',
                  { class: 'table-row', 'data-id': String(row.id) },
                  (config.columns ?? [])
                    .filter((column: any) => column.type !== 'seq')
                    .map((column: any) =>
                      h(
                        'span',
                        {
                          class: 'cell',
                          'data-key': String(column.field),
                        },
                        column.slots?.default && slots[column.slots.default]
                          ? slots[column.slots.default]({ row })
                          : String(row[column.field] ?? ''),
                      ),
                    ),
                ),
              )
            : [h('div', { class: 'empty' }, slots.empty?.())]),
          h('div', { class: 'pager' }, `total:${total.value}`),
        ]);
    },
  };
  return { VxeGrid };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const Alert = {
    name: 'Alert',
    props: ['message', 'type', 'showIcon'],
    setup(props: any) {
      return () =>
        h('div', { class: 'alert', 'data-type': props.type }, props.message);
    },
  };
  const Empty = {
    name: 'Empty',
    props: ['description'],
    setup(props: any) {
      return () => h('div', { class: 'empty' }, props.description);
    },
  };
  const Tag = {
    name: 'Tag',
    props: ['color'],
    setup(props: any, { slots }: any) {
      return () =>
        h(
          'span',
          { class: 'tag', 'data-color': props.color },
          slots.default?.(),
        );
    },
  };
  return { Alert, Empty, Tag };
});

const summary: AiUsageItem = {
  dimension: 'model',
  avgDurationMs: 6761,
  calls: 12,
  failures: 1,
  inputTokens: 3_306_499,
  modelKey: 'm1',
  modelName: 'm1-pro',
  outputTokens: 702_595,
  scene: 'chat',
};

function record(overrides: Partial<AiUsageRecord> = {}): AiUsageRecord {
  return {
    createTime: '2026-12-15T08:30:00Z',
    degradedFrom: null,
    durationMs: 6761,
    id: '101',
    inputTokens: 3_306_499,
    isSubCall: false,
    modelKey: 'm1',
    modelName: 'm1-pro',
    outputTokens: 702_595,
    scene: 'chat',
    stream: true,
    success: true,
    userId: '1',
    userName: 'admin',
    ...overrides,
  };
}

function mountModal(props: Record<string, unknown> = {}) {
  return mount(UsageDetailModal, {
    props: {
      days: 7,
      modelKey: 'm1',
      modelName: 'm1-pro',
      open: true,
      scene: 'chat',
      summary,
      ...props,
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  gridState.options = null;
  api.aiUsageRecords.mockResolvedValue({ rows: [], total: 0 });
});

describe('用量明细弹窗', () => {
  it('使用系统标准弹窗与 VxeGrid，并带上模型场景与汇总口径', async () => {
    api.aiUsageRecords.mockResolvedValue({ rows: [record()], total: 21 });
    const wrapper = mountModal();
    await flushPromises();

    expect(modalState.options.contentClass).toBe('usage-detail-content');
    expect(modalState.options.footer).toBe(false);
    expect(modalState.options.width).toBe(1180);
    expect(wrapper.find('.usage-detail-table').exists()).toBe(true);
    expect(gridState.options.height).toBe('auto');
    expect(gridState.options.pagerConfig).toMatchObject({ pageSize: 20 });
    expect(gridState.options.toolbarConfig).toEqual({ enabled: false });
    expect(gridState.options.proxyConfig.autoLoad).toBe(false);
    expect(gridState.options.rowConfig).toEqual({ keyField: 'id' });
    // 列标题必须经 t() 翻译，不得把裸 i18n key 交给表格
    expect(
      gridState.options.columns.map((column: any) => column.title),
    ).toEqual([
      '序号',
      '时间',
      '用户',
      '状态',
      '类型',
      '降级来源',
      'Token（入 / 出）',
      '耗时',
    ]);
    expect(api.aiUsageRecords).toHaveBeenCalledWith({
      days: 7,
      modelKey: 'm1',
      pageNum: 1,
      pageSize: 20,
      scene: 'chat',
    });
    expect(wrapper.find('.modal-title').text()).toContain('m1-pro');
    expect(wrapper.find('.tag').text()).toBe('对话');
    expect(
      wrapper
        .findAll('.alert')
        .some((node) => node.text().includes('子智能体')),
    ).toBe(true);

    const summaryEl = wrapper.find('.modal [title*="3,306,499"]');
    expect(summaryEl.exists()).toBe(true);
    expect(summaryEl.text()).toContain('3.31M / 702.6K');
    expect(summaryEl.text()).toContain('91.7%');

    const row = wrapper.find('.table-row[data-id="101"]');
    expect(row.find('[data-key="userName"]').text()).toBe('admin');
    expect(row.find('[data-key="status"] .tag').attributes('data-color')).toBe(
      'green',
    );
    expect(row.find('[data-key="type"]').text()).toContain('流式');
    expect(row.find('[data-key="tokens"]').text()).toContain('3.31M');
    expect(row.find('[data-key="tokens"]').text()).toContain('702.6K');
    expect(
      row.find('[data-key="tokens"] .text-success').attributes('title'),
    ).toBe('3,306,499');
    expect(row.find('[data-key="durationMs"]').text()).toContain('6.8 s');
    expect(row.find('[data-key="durationMs"] span').attributes('title')).toBe(
      '6,761 ms',
    );
  });

  it('用户维度按 userId 过滤，标题取昵称', async () => {
    api.aiUsageRecords.mockResolvedValue({ rows: [], total: 0 });
    const wrapper = mountModal({
      dimension: 'user',
      modelKey: null,
      scene: 'index',
      userId: '9',
      userName: 'alice',
    });
    await flushPromises();

    expect(api.aiUsageRecords).toHaveBeenCalledWith({
      days: 7,
      modelKey: null,
      pageNum: 1,
      pageSize: 20,
      scene: 'index',
      userId: '9',
    });
    expect(wrapper.find('.modal-title').text()).toContain('alice');
  });

  it('部门维度按 deptId 过滤，缺失部门名时退回主键', async () => {
    api.aiUsageRecords.mockResolvedValue({ rows: [], total: 0 });
    const wrapper = mountModal({
      deptId: '30',
      dimension: 'dept',
      modelKey: null,
      scene: 'memory',
      userId: null,
    });
    await flushPromises();

    expect(api.aiUsageRecords).toHaveBeenCalledWith({
      days: 7,
      deptId: '30',
      modelKey: null,
      pageNum: 1,
      pageSize: 20,
      scene: 'memory',
      userId: null,
    });
    expect(wrapper.find('.modal-title').text()).toContain('30');
  });

  it('子调用打标、昵称缺失回退用户 id，翻页按新页码请求', async () => {
    api.aiUsageRecords
      .mockResolvedValueOnce({
        rows: [
          record(),
          record({
            id: '102',
            isSubCall: true,
            stream: false,
            success: false,
            userId: '2',
            userName: null,
          }),
        ],
        total: 21,
      })
      .mockResolvedValueOnce({ rows: [record({ id: '103' })], total: 21 });

    const wrapper = mountModal();
    await flushPromises();

    const subRow = wrapper.find('.table-row[data-id="102"]');
    expect(subRow.find('[data-key="type"]').text()).toContain('子调用');
    expect(subRow.find('[data-key="type"]').text()).toContain('非流式');
    expect(
      subRow.find('[data-key="status"] .tag').attributes('data-color'),
    ).toBe('red');
    expect(subRow.find('[data-key="userName"]').text()).toBe('2');

    await wrapper.findComponent({ name: 'VxeGrid' }).vm.nextPage();
    await flushPromises();

    expect(api.aiUsageRecords).toHaveBeenLastCalledWith({
      days: 7,
      modelKey: 'm1',
      pageNum: 2,
      pageSize: 20,
      scene: 'chat',
    });
    expect(wrapper.find('.table-row[data-id="103"]').exists()).toBe(true);
  });

  it('加载失败展示错误并清空列表，关闭时同步 open', async () => {
    api.aiUsageRecords.mockRejectedValue(new Error('加载超时'));
    const wrapper = mountModal();
    await flushPromises();

    expect(wrapper.text()).toContain('加载超时');
    expect(wrapper.find('.table-row').exists()).toBe(false);
    expect(wrapper.find('.empty').text()).toContain('当前窗口内该目标');

    modalState.api.close();
    await flushPromises();
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });
});
