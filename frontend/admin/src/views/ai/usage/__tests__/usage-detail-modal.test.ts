import type { AiUsageItem, AiUsageRecord } from '@/api/ai/usage/model';

import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import UsageDetailModal from '../components/usage-detail-modal.vue';

const api = vi.hoisted(() => ({ aiUsageRecords: vi.fn() }));
vi.mock('@/api/ai/usage', () => api);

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

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const Table = {
    name: 'Table',
    props: [
      'columns',
      'dataSource',
      'loading',
      'pagination',
      'rowKey',
      'scroll',
      'size',
      'onChange',
    ],
    emits: ['change'],
    setup(props: any, { slots }: any) {
      return () =>
        h('div', { class: 'table' }, [
          ...(props.dataSource ?? []).map((record: any) =>
            h(
              'div',
              { class: 'table-row', 'data-id': String(record.id) },
              (props.columns ?? []).map((column: any) =>
                h(
                  'span',
                  {
                    class: 'cell',
                    'data-key': String(column.key ?? column.dataIndex),
                  },
                  slots.bodyCell
                    ? slots.bodyCell({ column, record })
                    : String(record[column.dataIndex] ?? ''),
                ),
              ),
            ),
          ),
          ...(props.dataSource?.length
            ? []
            : [h('div', { class: 'empty' }, slots.emptyText?.())]),
        ]);
    },
  };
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
  return { Alert, Empty, Table, Tag };
});

const summary: AiUsageItem = {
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
  api.aiUsageRecords.mockResolvedValue({ rows: [], total: 0 });
});

describe('用量明细弹窗', () => {
  it('使用系统标准弹窗并带上模型场景与汇总口径', async () => {
    api.aiUsageRecords.mockResolvedValue({ rows: [record()], total: 21 });
    const wrapper = mountModal();
    await flushPromises();

    expect(modalState.options.contentClass).toBe('usage-detail-content');
    expect(modalState.options.footer).toBe(false);
    expect(modalState.options.width).toBe(1180);
    expect(wrapper.find('.usage-detail-table').exists()).toBe(true);
    expect(wrapper.findComponent({ name: 'Table' }).props('scroll')).toEqual({
      x: 'max-content',
      y: '100%',
    });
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
    expect(row.find('[data-key="duration"]').text()).toContain('6.8 s');
    expect(row.find('[data-key="duration"] span').attributes('title')).toBe(
      '6,761 ms',
    );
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

    wrapper
      .findComponent({ name: 'Table' })
      .vm.$emit('change', { current: 2, pageSize: 20 });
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

    modalState.api.close();
    await flushPromises();
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });
});
