import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import FlowActions from '../actions/flow-actions.vue';
import { resetApprovalWriteKeys } from '../approval-write';

const state = vi.hoisted(() => ({
  access: vi.fn(() => true),
  confirms: [] as any[],
  message: {
    error: vi.fn(),
    info: vi.fn(),
    success: vi.fn(),
    warning: vi.fn(),
  },
  modalApis: [] as any[],
  modalOptions: [] as any[],
  reasonModals: [] as any[],
}));

const api = vi.hoisted(() => ({
  cancelProcessApply: vi.fn(),
  claimTask: vi.fn(),
  currentTaskAllUser: vi.fn(async () => []),
  deleteByInstanceIds: vi.fn(),
  takeBack: vi.fn(),
  taskOperation: vi.fn(),
  terminationTask: vi.fn(),
  updateAssignee: vi.fn(),
  urgeTask: vi.fn(),
}));

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: vi.fn() }),
}));
vi.mock('@/api/workflow/instance', () => ({
  cancelProcessApply: api.cancelProcessApply,
  deleteByInstanceIds: api.deleteByInstanceIds,
}));
vi.mock('@/api/workflow/task', () => ({
  claimTask: api.claimTask,
  currentTaskAllUser: api.currentTaskAllUser,
  takeBack: api.takeBack,
  taskOperation: api.taskOperation,
  terminationTask: api.terminationTask,
  updateAssignee: api.updateAssignee,
  urgeTask: api.urgeTask,
}));
vi.mock('@/components', () => ({
  useVbenModal: (options: any) => {
    state.modalOptions.push(options);
    const modalApi = {
      close: vi.fn(),
      open: vi.fn(),
      setData: vi.fn(),
    };
    state.modalApis.push(modalApi);
    const Modal = {
      name: 'ModalStub',
      setup: () => () => null,
    };
    return [Modal, modalApi];
  },
}));
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: state.access }),
}));
vi.mock('@/components/selectors', () => ({
  createUserSelectorSource: () => ({}),
  userSelectorColumns: () => [],
  userSelectorLabels: () => ({}),
  userStatusOptions: () => [],
}));
vi.mock('@/utils', () => ({
  getPopupContainer: () => document.body,
}));
vi.mock('@mud/foundation', () => ({
  cn: (...values: unknown[]) => values.filter(Boolean).join(' '),
}));
vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({
    t: (key: string) => key.split('.').pop() || key,
  }),
}));
vi.mock('@mud/ui/business/selector', () => ({
  SelectorDialog: {
    name: 'SelectorDialog',
    props: [
      'open',
      'mode',
      'title',
      'allowKeys',
      'columns',
      'labels',
      'source',
      'statusOptions',
    ],
    emits: ['finish', 'update:open'],
    setup: () => () => h('div', { class: 'selector-stub' }),
  },
}));
vi.mock('@antdv-next/icons', () => {
  const Icon = { setup: () => () => h('i') };
  return {
    ArrowLeftOutlined: Icon,
    BellOutlined: Icon,
    CheckOutlined: Icon,
    EditOutlined: Icon,
    ExclamationCircleOutlined: Icon,
    MenuOutlined: Icon,
    RollbackOutlined: Icon,
    UsergroupAddOutlined: Icon,
    UsergroupDeleteOutlined: Icon,
    UserOutlined: Icon,
  };
});
vi.mock('antdv-next', async () => {
  const { defineComponent, h: build } = await import('vue');
  const Dropdown = defineComponent({
    name: 'AntDropdown',
    emits: ['menuClick'],
    setup(_: unknown, { slots }: any) {
      return () => build('div', { class: 'dropdown-stub' }, slots.default?.());
    },
  });
  return {
    Dropdown,
    Space: {
      name: 'AntSpace',
      setup(_: unknown, { slots }: any) {
        return () => build('div', slots.default?.());
      },
    },
  };
});
vi.mock('../approval-modal.vue', () => ({
  default: { name: 'ApprovalModalStub' },
}));
vi.mock('../approval-rejection-modal.vue', () => ({
  default: { name: 'RejectionModalStub' },
}));
vi.mock('../flow-interfere-modal.vue', () => ({
  default: { name: 'FlowInterfereModalStub' },
}));
vi.mock('../helper', () => ({
  approveWithReasonModal: (options: any) => {
    state.reasonModals.push(options);
  },
}));

function createTask(overrides: Record<string, unknown> = {}) {
  return {
    businessId: 'biz-1',
    buttonList: ['back', 'copy'],
    claimable: false,
    flowStatus: 'waiting',
    formCustom: 'Y',
    id: 'task-1',
    nodeCode: 'approve-node',
    ...overrides,
  } as any;
}

function mountActions(props: Record<string, unknown> = {}) {
  return mount(FlowActions, {
    props: {
      buttonPermissions: { back: true, transfer: true, trust: true },
      onlineForm: { validate: vi.fn(), getData: vi.fn() },
      task: createTask(),
      type: 'approve',
      taskVersion: 7,
      ...props,
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  resetApprovalWriteKeys();
  state.access.mockReturnValue(true);
  state.confirms = [];
  state.modalApis = [];
  state.modalOptions = [];
  state.reasonModals = [];
  (window as any).message = state.message;
  (window as any).modal = {
    confirm: vi.fn((options: any) => {
      state.confirms.push(options);
      return options.onOk?.();
    }),
    info: vi.fn(),
  };
  api.claimTask.mockResolvedValue(undefined);
  api.taskOperation.mockResolvedValue(undefined);
});

describe('FlowActions 权限显隐', () => {
  it('无 workflow:task:edit 权限时不渲染审批操作按钮', () => {
    state.access.mockReturnValue(false);
    const wrapper = mountActions();
    expect(wrapper.findAll('a-button')).toHaveLength(0);
  });

  it('有权限时渲染同意与节点配置的驳回/其他按钮', () => {
    const wrapper = mountActions();
    const texts = wrapper.findAll('a-button').map((item) => item.text());
    expect(texts).toContain('通过');
    expect(texts).toContain('驳回');
    expect(texts).toContain('其他');

    const noBack = mountActions({ buttonPermissions: {} });
    const noBackTexts = noBack.findAll('a-button').map((item) => item.text());
    expect(noBackTexts).toContain('通过');
    expect(noBackTexts).not.toContain('驳回');
    expect(noBackTexts).not.toContain('其他');
  });
});

describe('FlowActions 弹窗参数与动作元数据', () => {
  it('同意与驳回打开弹窗时透传 taskVersion 与在线表单句柄', async () => {
    const wrapper = mountActions();
    const buttons = wrapper.findAll('a-button');
    const approve = buttons.find((item) => item.text() === '通过');
    const reject = buttons.find((item) => item.text() === '驳回');
    if (!approve || !reject) throw new Error('未渲染审批按钮');

    await approve.trigger('click');
    await reject.trigger('click');

    // useVbenModal 依次创建驳回、审批、流程干预三个弹窗句柄
    const approveData = state.modalApis[1]?.setData.mock.calls[0]?.[0];
    expect(approveData).toMatchObject({
      assignPermission: false,
      copyPermission: false,
      taskId: 'task-1',
      taskVersion: 7,
    });
    expect(approveData.onlineForm).toBeDefined();
    const rejectData = state.modalApis[0]?.setData.mock.calls[0]?.[0];
    expect(rejectData).toMatchObject({
      nodeCode: 'approve-node',
      taskId: 'task-1',
      taskVersion: 7,
    });
    expect(state.modalApis[1]?.open).toHaveBeenCalled();
    expect(state.modalApis[0]?.open).toHaveBeenCalled();
  });

  it('转办动作携带幂等键与期望版本', async () => {
    const wrapper = mountActions();
    await wrapper
      .findComponent({ name: 'AntDropdown' })
      .vm.$emit('menuClick', { key: 'transfer' });
    await wrapper
      .findComponent({ name: 'SelectorDialog' })
      .vm.$emit('finish', [{ raw: { nickName: '李四', userId: 'u1' } }]);
    await flushPromises();
    expect(state.reasonModals).toHaveLength(1);

    await state.reasonModals[0].onOk('请转办');

    expect(api.taskOperation).toHaveBeenCalledWith(
      { message: '请转办', taskId: 'task-1', userId: 'u1' },
      'transferTask',
      expect.objectContaining({
        expectedVersion: 7,
        idempotencyKey: expect.stringMatching(/^mud-workflow:transfer:task-1:/),
      }),
    );
    expect(wrapper.emitted('reload')).toBeTruthy();
  });

  it('认领动作携带幂等键与期望版本', async () => {
    const wrapper = mountActions({
      task: createTask({ claimable: true }),
      type: 'admin',
    });
    const claim = wrapper
      .findAll('a-button')
      .find((item) => item.text() === '认领任务');
    if (!claim) throw new Error('未渲染认领按钮');

    await claim.trigger('click');
    await flushPromises();

    expect(state.confirms).toHaveLength(1);
    expect(api.claimTask).toHaveBeenCalledWith(
      'task-1',
      expect.objectContaining({
        expectedVersion: 7,
        idempotencyKey: expect.stringMatching(/^mud-workflow:claim:task-1:/),
      }),
    );
    expect(wrapper.emitted('reload')).toBeTruthy();
  });
});
