import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { workflowContextKey } from '../../context.js';
import WorkflowUserPicker from '../WorkflowUserPicker.vue';

const state = vi.hoisted(() => ({
  tableProps: null as any,
}));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(props: any, { slots }: any) {
      return () => h('div', [props.message, slots.default?.()]);
    },
  });
  return {
    Alert: passthrough('AntAlert', ['message']),
    Button: {
      name: 'AntButton',
      props: ['disabled'],
      setup(props: any, { attrs, slots }: any) {
        return () =>
          h(
            'button',
            { ...attrs, disabled: props.disabled },
            slots.default?.(),
          );
      },
    },
    Input: {
      name: 'AntInput',
      props: ['value'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            value: props.value,
            onInput: (event: Event) =>
              emit('update:value', (event.target as HTMLInputElement).value),
          });
      },
    },
    Modal: {
      name: 'AntModal',
      props: ['open', 'title'],
      setup(props: any, { slots }: any) {
        return () =>
          props.open ? h('div', { class: 'modal' }, slots.default?.()) : null;
      },
    },
    Space: passthrough('AntSpace'),
    Spin: passthrough('AntSpin'),
    Table: {
      name: 'AntTable',
      props: [
        'columns',
        'dataSource',
        'pagination',
        'preserveSelectedRowKeys',
        'rowKey',
        'rowSelection',
        'size',
      ],
      setup(props: any) {
        state.tableProps = props;
        return () => h('div', { class: 'table-stub' });
      },
    },
    Tag: {
      name: 'AntTag',
      emits: ['close'],
      setup(_: unknown, { emit, slots }: any) {
        return () =>
          h('span', { class: 'tag' }, [
            slots.default?.(),
            h('button', {
              class: 'tag-close',
              onClick: () => emit('close'),
            }),
          ]);
      },
    },
  };
});

const users = [
  { userId: 'u1', userName: 'alice', nickName: '爱丽丝' },
  { userId: 'u2', userName: 'bob', nickName: '鲍勃' },
  { userId: 'u3', userName: 'carol', nickName: '卡罗尔' },
];

const listUsers = vi.hoisted(() => vi.fn());

function mountPicker(props: Record<string, unknown> = {}) {
  return mount(WorkflowUserPicker, {
    props: {
      multiple: true,
      open: true,
      ...props,
    },
    global: {
      provide: {
        [workflowContextKey as symbol]: {
          api: { directory: { listUsers } },
          hasAccess: () => true,
        },
      },
      stubs: { Teleport: true },
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  state.tableProps = null;
  listUsers.mockImplementation(async (query: { pageNum?: number }) => {
    if (query.pageNum === 2) {
      return { rows: [users[2]], total: 3 };
    }
    return { rows: [users[0], users[1]], total: 3 };
  });
});

describe('人员选择弹窗', () => {
  it('跨页勾选保留已选人员，翻页不丢失', async () => {
    const wrapper = mountPicker();
    await flushPromises();

    state.tableProps.rowSelection.onChange(['u1'], [users[0]]);
    state.tableProps.pagination.onChange(2);
    await flushPromises();
    expect(listUsers).toHaveBeenCalledWith(
      expect.objectContaining({ pageNum: 2 }),
    );

    state.tableProps.rowSelection.onChange(['u1', 'u3'], [users[2]]);
    await flushPromises();
    await wrapper
      .findAll('button')
      .find((button) => button.text().includes('确定'))
      ?.trigger('click');

    expect(wrapper.emitted('confirm')?.[0]?.[0]).toEqual([users[0], users[2]]);
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });

  it('移除已选人员后确认结果同步减少', async () => {
    const wrapper = mountPicker({ selected: [users[0], users[1]] });
    await flushPromises();
    expect(wrapper.findAll('.tag')).toHaveLength(2);

    await wrapper.findAll('.tag-close')[0]?.trigger('click');
    await flushPromises();
    await wrapper
      .findAll('button')
      .find((button) => button.text().includes('确定'))
      ?.trigger('click');

    expect(wrapper.emitted('confirm')?.[0]?.[0]).toEqual([users[1]]);
  });

  it('单选模式只保留最后选择的一人', async () => {
    const wrapper = mountPicker({ multiple: false });
    await flushPromises();

    state.tableProps.rowSelection.onChange(['u1'], [users[0]]);
    state.tableProps.rowSelection.onChange(['u2'], [users[1]]);
    await flushPromises();
    await wrapper
      .findAll('button')
      .find((button) => button.text().includes('确定'))
      ?.trigger('click');

    expect(wrapper.emitted('confirm')?.[0]?.[0]).toEqual([users[1]]);
  });

  it('超出允许范围的人员被过滤', async () => {
    listUsers.mockResolvedValue({ rows: users, total: 3 });
    const wrapper = mountPicker({ allowUserIds: ['u1'] });
    await flushPromises();
    expect(state.tableProps.dataSource).toEqual([users[0]]);

    state.tableProps.rowSelection.onChange(['u1', 'u2'], [users[0], users[1]]);
    await flushPromises();
    await wrapper
      .findAll('button')
      .find((button) => button.text().includes('确定'))
      ?.trigger('click');
    expect(wrapper.emitted('confirm')?.[0]?.[0]).toEqual([users[0]]);
  });
});
