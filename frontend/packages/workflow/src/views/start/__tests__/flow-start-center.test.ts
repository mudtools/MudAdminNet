import { flushPromises, mount } from '@vue/test-utils';
import { reactive } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { workflowContextKey } from '../../context.js';
import FlowStartCenter from '../FlowStartCenter.vue';

const state = vi.hoisted(() => ({
  message: {
    error: vi.fn(),
    info: vi.fn(),
    success: vi.fn(),
    warning: vi.fn(),
  },
  openOnlineStart: vi.fn(),
  openTaskList: vi.fn(),
  route: { query: {} as Record<string, unknown> },
  router: {
    push: vi.fn(async () => undefined),
    replace: vi.fn(async () => undefined),
    resolve: vi.fn(() => ({
      matched: [{ meta: { domain: 'biz' } }],
      name: 'LeaveStart',
      path: '/workflow/leave/start',
    })),
  },
}));

const api = vi.hoisted(() => ({ list: vi.fn() }));

const taskApi = vi.hoisted(() => ({
  pageCopies: vi.fn(async () => ({ rows: [], total: 0 })),
  pageFinished: vi.fn(async () => ({ rows: [], total: 0 })),
  pageInstances: vi.fn(async () => ({ rows: [], total: 0 })),
  pageWaiting: vi.fn(async () => ({ rows: [], total: 0 })),
}));

vi.mock('vue-router', () => ({
  useRoute: () => state.route,
  useRouter: () => state.router,
}));
vi.mock('@antdv-next/icons', () => {
  const stub = { setup: () => () => null };
  return {
    AppstoreOutlined: stub,
    CalendarOutlined: stub,
    ClockCircleOutlined: stub,
    CompassOutlined: stub,
    DownOutlined: stub,
    FileTextOutlined: stub,
    MoneyCollectOutlined: stub,
    SafetyCertificateOutlined: stub,
    SearchOutlined: stub,
    ShoppingCartOutlined: stub,
  };
});
vi.mock('@mud/ui/icons', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    IconifyIcon: defineComponent({
      name: 'IconifyIcon',
      props: ['icon'],
      setup(props: any) {
        return () => h('i', { class: 'iconify-stub', 'data-icon': props.icon });
      },
    }),
  };
});
vi.mock('@mud/ui/business', async () => {
  const { defineComponent, h } = await import('vue');
  const Page = defineComponent({
    name: 'MockPage',
    props: [
      'title',
      'description',
      'icon',
      'contentClass',
      'autoContentHeight',
    ],
    setup(props: any, { slots }: any) {
      return () =>
        h('div', [
          props.title,
          props.description,
          slots.default?.(),
          slots.extra?.(),
        ]);
    },
  });
  return { Page };
});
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
          props.title,
          props.subTitle,
          slots.default?.(),
          slots.action?.(),
          slots.extra?.(),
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
    Skeleton: passthrough('AntSkeleton'),
    Tooltip: {
      name: 'AntTooltip',
      props: ['title'],
      setup(_: unknown, { slots }: any) {
        return () => h('div', slots.default?.());
      },
    },
    message: state.message,
  };
});

const online = {
  categoryName: '人事',
  definitionId: '9007199254740992',
  flowCode: 'demo_leave',
  flowName: '请假申请',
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
          api: { start: api, task: taskApi },
          hasAccess: () => true,
          namespace: 'workflow-test',
          openOnlineStart: state.openOnlineStart,
          openTaskList: state.openTaskList,
        },
      },
    },
  });
}

function cardByText(wrapper: ReturnType<typeof render>, text: string) {
  return wrapper
    .findAll('button')
    .find((button) => button.text().includes(text));
}

beforeEach(() => {
  vi.clearAllMocks();
  localStorage.clear();
  state.route = reactive({ query: {} });
  state.router.resolve.mockReturnValue({
    matched: [{ meta: { domain: 'biz' } }],
    name: 'LeaveStart',
    path: '/workflow/leave/start',
  });
});

describe('共享发起中心（独立整页跳转）', () => {
  it('点击在线表单卡片跳转独立发起页，不加载表单详情', async () => {
    const wrapper = render([online]);
    await flushPromises();

    await cardByText(wrapper, '请假申请')?.trigger('click');
    await flushPromises();

    expect(state.openOnlineStart).toHaveBeenCalledWith('9007199254740992');
    expect(state.router.push).not.toHaveBeenCalled();
    expect(api.list).toHaveBeenCalledTimes(1);
  });

  it('业务表单命中业务路由时跳转对应页面', async () => {
    const business = {
      ...online,
      formPath: '/workflow/leave/start',
      formType: 1,
    };
    const wrapper = render([business]);
    await flushPromises();

    await cardByText(wrapper, '请假申请')?.trigger('click');
    await flushPromises();

    expect(state.router.push).toHaveBeenCalledWith({
      path: '/workflow/leave/start',
      query: {
        definitionId: '9007199254740992',
        flowCode: 'demo_leave',
        from: 'start-center',
      },
    });
    expect(state.openOnlineStart).not.toHaveBeenCalled();
  });

  it('业务表单业务路由不可达时卡片禁用', async () => {
    state.router.resolve.mockReturnValue({
      matched: [{ meta: {} }],
      name: 'LeaveStart',
      path: '/workflow/leave/start',
    } as never);
    const business = {
      ...online,
      formPath: '/workflow/leave/start',
      formType: 1,
    };
    const wrapper = render([business]);
    await flushPromises();

    expect(
      cardByText(wrapper, '请假申请')?.attributes('disabled'),
    ).toBeDefined();
  });

  it('深链 definitionId 命在线表单时跳转独立发起页', async () => {
    state.route.query.definitionId = online.definitionId;
    render([online]);
    await flushPromises();

    expect(state.openOnlineStart).toHaveBeenCalledWith(online.definitionId);
  });

  it('深链未命中时提示并保留列表', async () => {
    state.route.query.definitionId = '404040404';
    const wrapper = render([online]);
    await flushPromises();

    expect(state.message.warning).toHaveBeenCalledWith(
      expect.stringContaining('未找到指定的可发起流程'),
    );
    expect(wrapper.text()).toContain('请假申请');
  });

  it('按流程分类分组并提供搜索', async () => {
    const wrapper = render([
      online,
      {
        categoryName: '财务',
        definitionId: '9007199254740994',
        flowCode: 'expense_flow',
        flowName: '费用报销',
        formId: '9007199254740995',
        formName: '差旅报销单',
        formType: 0,
        version: 'V1',
      },
    ]);
    await flushPromises();

    expect(wrapper.text()).toContain('人事');
    expect(wrapper.text()).toContain('财务');

    const search = wrapper.findAll('input')[0];
    await search?.setValue('差旅');
    expect(wrapper.text()).toContain('搜索结果（1）');
    expect(wrapper.text()).toContain('费用报销');
    expect(wrapper.text()).not.toContain('请假申请');
  });

  it('列表为空时展示明确空态', async () => {
    const wrapper = render([]);
    await flushPromises();

    expect(wrapper.text()).toContain('暂无可发起的流程');
  });
});
