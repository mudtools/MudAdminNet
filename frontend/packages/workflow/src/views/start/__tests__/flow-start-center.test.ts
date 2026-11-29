import { flushPromises, mount } from '@vue/test-utils';

import { BusinessException } from '@mud/contracts/http';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { workflowContextKey } from '../../context.js';
import FlowStartCenter from '../FlowStartCenter.vue';

const state = vi.hoisted(() => ({
  message: {
    error: vi.fn(),
    success: vi.fn(),
    warning: vi.fn(),
  },
  modalConfirm: vi.fn(),
  renderer: {
    getData: vi.fn(() => ({ leaveDays: 1 })),
    reset: vi.fn(),
    validate: vi.fn(async () => true),
    waitForUploads: vi.fn(async () => undefined),
  },
  route: { query: {} as Record<string, unknown> },
  router: {
    push: vi.fn(async () => undefined),
    resolve: vi.fn(() => ({
      matched: [{ meta: { domain: 'biz' } }],
      name: 'LeaveStart',
      path: '/workflow/leave/start',
    })),
  },
}));

const api = vi.hoisted(() => ({
  list: vi.fn(),
  loadOnlineForm: vi.fn(),
  startOnline: vi.fn(),
}));

vi.mock('vue-router', () => ({
  useRoute: () => state.route,
  useRouter: () => state.router,
}));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(props: any, { slots }: any) {
      return () =>
        h('div', [
          props.message,
          props.description,
          slots.default?.(),
          slots.action?.(),
        ]);
    },
  });
  return {
    Alert: passthrough('AntAlert', ['message', 'type']),
    Button: {
      name: 'AntButton',
      setup(_: unknown, { slots }: any) {
        return () => h('button', slots.default?.());
      },
    },
    Card: passthrough('AntCard', ['title']),
    Empty: Object.assign(passthrough('AntEmpty', ['description']), {
      PRESENTED_IMAGE_SIMPLE: 'empty',
    }),
    Input: {
      name: 'AntInput',
      props: ['value', 'placeholder'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            value: props.value,
            placeholder: props.placeholder,
            onInput: (event: Event) =>
              emit('update:value', (event.target as HTMLInputElement).value),
          });
      },
    },
    message: state.message,
    Modal: { confirm: state.modalConfirm },
    Spin: passthrough('AntSpin'),
    Tag: passthrough('AntTag'),
  };
});
vi.mock('../FormRender.vue', () => ({
  default: {
    name: 'FormRender',
    props: ['content', 'fieldPermissions', 'modelValue'],
    emits: ['change'],
    setup(_: unknown, { expose }: any) {
      expose(state.renderer);
      return () => null;
    },
  },
}));

const online = {
  definitionId: '9007199254740992',
  flowCode: 'demo_leave',
  flowName: '请假申请',
  formCategoryName: '人事',
  formId: '9007199254740993',
  formName: '请假表单',
  formType: 0,
  version: 'V1',
};

function render(items: any[]) {
  api.list.mockResolvedValue(items);
  return mount(FlowStartCenter, {
    global: {
      provide: {
        [workflowContextKey as symbol]: {
          api: { start: api },
          hasAccess: () => true,
          namespace: 'workflow-test',
        },
      },
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  localStorage.clear();
  state.route.query = {};
  state.renderer.getData.mockReturnValue({ leaveDays: 1 });
  state.renderer.validate.mockResolvedValue(true);
  api.loadOnlineForm.mockResolvedValue({
    fieldPermissions: '{"leaveDays":"required"}',
    form: { formContent: '{}', formName: '请假表单' },
  });
  api.startOnline.mockResolvedValue(undefined);
});

describe('共享发起中心', () => {
  it('在线表单按字符串 definitionId 加载、校验并提交', async () => {
    const wrapper = render([online]);
    await flushPromises();

    expect(api.loadOnlineForm).toHaveBeenCalledWith('9007199254740992');
    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(true);
    expect(wrapper.text()).toContain('请假申请');

    const startButton = wrapper
      .findAll('button')
      .find((button) => button.text() === '发起');
    expect(startButton).toBeDefined();
    await startButton?.trigger('click');
    await flushPromises();

    expect(state.renderer.waitForUploads).toHaveBeenCalledOnce();
    expect(state.renderer.validate).toHaveBeenCalledOnce();
    expect(api.startOnline).toHaveBeenCalledWith({
      businessTitle: expect.stringContaining('请假申请'),
      definitionId: '9007199254740992',
      formData: { leaveDays: 1 },
    });
    expect(state.router.push).toHaveBeenCalledWith({
      path: '/task/taskWaiting',
    });
  });

  it('发起成功后先清理表单，导航失败不再误报发起失败', async () => {
    state.router.push.mockRejectedValueOnce(new Error('导航失败'));
    const wrapper = render([online]);
    await flushPromises();

    const startButton = wrapper
      .findAll('button')
      .find((button) => button.text() === '发起');
    await startButton?.trigger('click');
    await flushPromises();

    expect(state.message.success).toHaveBeenCalledWith('发起成功');
    expect(state.message.error).not.toHaveBeenCalled();
    expect(state.message.warning).toHaveBeenCalledWith(
      '流程已发起，但未能自动打开待办页面，请手动前往待办任务查看',
    );
    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(false);
    expect(
      JSON.parse(localStorage.getItem('workflow-test:start:usage') ?? '{}')[
        online.definitionId
      ].count,
    ).toBe(1);
    expect(api.startOnline).toHaveBeenCalledOnce();
  });

  it('发起接口失败时保留表单与草稿，不记录使用频次', async () => {
    api.startOnline.mockRejectedValueOnce(new Error('提交失败'));
    const wrapper = render([online]);
    await flushPromises();

    const startButton = wrapper
      .findAll('button')
      .find((button) => button.text() === '发起');
    await startButton?.trigger('click');
    await flushPromises();

    expect(state.message.error).toHaveBeenCalledWith('提交失败');
    expect(state.message.success).not.toHaveBeenCalled();
    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(true);
    expect(localStorage.getItem('workflow-test:start:usage')).toBeNull();
  });

  it('业务流程不加载在线表单，并携带字符串 definitionId 安全跳转', async () => {
    const wrapper = render([
      {
        definitionId: '9007199254740992',
        flowCode: 'demo_leave',
        flowName: '请假申请',
        formPath: '/workflow/leave/start',
        formType: 1,
        version: 'V1',
      },
    ]);
    await flushPromises();

    expect(api.loadOnlineForm).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('该流程使用业务表单');
    const businessButton = wrapper
      .findAll('button')
      .find((button) => button.text() === '打开业务表单');
    expect(businessButton).toBeDefined();
    await businessButton?.trigger('click');
    await flushPromises();

    expect(state.router.push).toHaveBeenCalledWith({
      path: '/workflow/leave/start',
      query: {
        definitionId: '9007199254740992',
        flowCode: 'demo_leave',
        from: 'start-center',
      },
    });
  });

  it('详情被拒绝时展示错误并保留流程列表用于重试', async () => {
    api.loadOnlineForm.mockRejectedValueOnce(new Error('无权发起该流程'));
    const wrapper = render([online]);
    await flushPromises();

    expect(wrapper.text()).toContain('无权发起该流程');
    expect(wrapper.text()).toContain('请假申请');
    expect(
      wrapper.findAll('button').some((button) => button.text() === '重试'),
    ).toBe(true);
    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(false);
  });

  it('详情权限被拒绝时刷新可发起列表并移除失效选择', async () => {
    api.list.mockResolvedValueOnce([online]).mockResolvedValueOnce([]);
    api.loadOnlineForm.mockRejectedValueOnce(
      new BusinessException(403, '无权发起该流程'),
    );
    const wrapper = render([online]);
    await flushPromises();

    expect(api.list).toHaveBeenCalledTimes(2);
    expect(wrapper.text()).toContain('暂无可发起的流程');
    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(false);
  });

  it('列表为空时展示明确空态', async () => {
    const wrapper = render([]);
    await flushPromises();

    expect(wrapper.text()).toContain('暂无可发起的流程');
    expect(api.loadOnlineForm).not.toHaveBeenCalled();
  });
});
