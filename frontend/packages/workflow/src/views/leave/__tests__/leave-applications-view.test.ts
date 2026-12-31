import { flushPromises, mount } from '@vue/test-utils';
import { ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { workflowContextKey } from '../../context.js';
import LeaveApplicationsView from '../LeaveApplicationsView.vue';

const hasEdit = ref(false);
const state = vi.hoisted(() => ({
  list: vi.fn(),
}));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(props: any, { slots }: any) {
      return () =>
        h('div', { class: name }, [props.message, slots.default?.()]);
    },
  });
  return {
    Alert: passthrough('AntAlert', ['message']),
    Button: {
      name: 'AntButton',
      setup(_: unknown, { attrs, slots }: any) {
        return () => h('button', attrs, slots.default?.());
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
    Select: {
      name: 'AntSelect',
      props: ['value', 'options'],
      emits: ['update:value'],
      setup() {
        return () => h('div', { class: 'select' });
      },
    },
    Space: passthrough('AntSpace'),
  };
});
vi.mock('@mud/ui/business/data-table', async () => {
  const { h } = await import('vue');
  return {
    DataTable: {
      name: 'DataTable',
      props: ['columns', 'dataSource', 'pagination', 'rowKey'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'div',
            { class: 'data-table' },
            (props.dataSource ?? []).flatMap((record: unknown) =>
              (props.columns ?? []).map((column: unknown) =>
                slots.bodyCell?.({ column, record }),
              ),
            ),
          );
      },
    },
  };
});
vi.mock('../LeaveStartView.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'LeaveStartView',
      setup() {
        return () => h('div', { class: 'leave-start' });
      },
    },
  };
});

function mountView() {
  return mount(LeaveApplicationsView, {
    global: {
      provide: {
        [workflowContextKey as symbol]: {
          api: {
            leave: {
              list: state.list,
            },
          },
          hasAccess: (codes: string[]) =>
            codes.includes('workflow:leave:edit') ? hasEdit.value : true,
        },
      },
      stubs: { Teleport: true },
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  hasEdit.value = false;
  state.list.mockResolvedValue({ rows: [], total: 0 });
});

describe('请假申请列表', () => {
  it('编辑按钮随权限变化实时显隐', async () => {
    state.list.mockResolvedValue({
      rows: [
        {
          applyCode: 'LEAVE-1',
          endDate: '2026-12-02',
          id: 1,
          leaveDays: 3,
          leaveType: 1,
          startDate: '2026-11-30',
          status: '1',
        },
      ],
      total: 1,
    });
    const wrapper = mountView();
    await flushPromises();
    const editButton = () =>
      wrapper
        .findAll('button')
        .find((button) => button.text().includes('编辑'));
    expect(editButton()).toBeUndefined();

    hasEdit.value = true;
    await flushPromises();

    expect(editButton()).toBeTruthy();
  });

  it('查询按申请编号与请假类型过滤，重置后恢复空条件', async () => {
    const wrapper = mountView();
    await flushPromises();
    await wrapper.find('input').setValue('LEAVE-1');
    await wrapper
      .findComponent({ name: 'AntSelect' })
      .vm.$emit('update:value', '1');
    await wrapper
      .findAll('button')
      .find((button) => button.text() === '查询')
      ?.trigger('click');
    await flushPromises();

    expect(state.list).toHaveBeenLastCalledWith({
      applyCode: 'LEAVE-1',
      leaveType: '1',
      pageNum: 1,
      pageSize: 10,
    });

    await wrapper
      .findAll('button')
      .find((button) => button.text() === '重置')
      ?.trigger('click');
    await flushPromises();

    expect(state.list).toHaveBeenLastCalledWith({
      applyCode: '',
      leaveType: undefined,
      pageNum: 1,
      pageSize: 10,
    });
  });

  it('缺少请假 API 时展示明确错误', async () => {
    const wrapper = mount(LeaveApplicationsView, {
      global: {
        provide: {
          [workflowContextKey as symbol]: {
            api: { leave: undefined },
            hasAccess: () => true,
          },
        },
      },
    });
    await flushPromises();

    expect(wrapper.text()).toContain('组合根未注入请假 API resolver');
  });

  it('弹窗内取消按钮关闭弹窗且不再依赖外层确认', async () => {
    const wrapper = mountView();
    await flushPromises();
    await wrapper
      .findAll('button')
      .find((button) => button.text() === '发起请假')
      ?.trigger('click');
    await flushPromises();
    expect(wrapper.find('.modal').exists()).toBe(true);

    await wrapper.findComponent({ name: 'LeaveStartView' }).vm.$emit('cancel');
    await flushPromises();

    expect(wrapper.find('.modal').exists()).toBe(false);
  });
});
