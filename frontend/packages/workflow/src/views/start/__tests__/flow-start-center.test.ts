import { flushPromises, mount } from '@vue/test-utils';
import { reactive } from 'vue';

import { BusinessException } from '@mud/contracts/http';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { workflowContextKey } from '../../context.js';
import FlowStartCenter from '../FlowStartCenter.vue';

const state = vi.hoisted(() => ({
  message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
  renderer: {
    getData: vi.fn(() => ({ leaveDays: 1 })),
    reset: vi.fn(),
    validate: vi.fn(async () => true),
    waitForUploads: vi.fn(async () => undefined),
  },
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

const api = vi.hoisted(() => ({
  list: vi.fn(),
  loadOnlineForm: vi.fn(),
  startOnline: vi.fn(),
  preview: vi.fn(),
}));

const taskApi = vi.hoisted(() => ({
  pageWaiting: vi.fn(async () => ({ rows: [], total: 0 })),
  pageFinished: vi.fn(async () => ({ rows: [], total: 0 })),
  pageCopies: vi.fn(async () => ({ rows: [], total: 0 })),
  pageInstances: vi.fn(async () => ({ rows: [], total: 0 })),
}));

const openTaskList = vi.hoisted(() => vi.fn());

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
    Badge: passthrough('AntBadge', ['count']),
    Button: {
      name: 'AntButton',
      setup(_: unknown, { slots }: any) {
        return () => h('button', slots.default?.());
      },
    },
    Drawer: {
      name: 'AntDrawer',
      props: ['open', 'title'],
      setup(props: any, { slots }: any) {
        return () =>
          props.open ? h('div', [props.title, slots.default?.()]) : null;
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
    Result: passthrough('AntResult', ['title', 'subTitle', 'status']),
    Skeleton: passthrough('AntSkeleton'),
    Space: passthrough('AntSpace'),
    Spin: passthrough('AntSpin'),
    Tag: passthrough('AntTag'),
    Tooltip: {
      name: 'AntTooltip',
      props: ['title'],
      setup(_: unknown, { slots }: any) {
        return () => h('div', slots.default?.());
      },
    },
    message: state.message,
    Modal: {
      name: 'AntModal',
      props: ['open', 'title'],
      setup(props: any, { slots }: any) {
        return () =>
          props.open ? h('div', [props.title, slots.default?.()]) : null;
      },
    },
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
vi.mock('../../preview/FlowPreviewList.vue', () => ({
  default: { name: 'FlowPreviewList', setup: () => () => null },
}));
vi.mock('../business-start-forms.js', async () => {
  const { defineComponent, h } = await import('vue');
  const StubBusinessForm = defineComponent({
    name: 'StubBusinessForm',
    props: ['definitionId', 'title', 'showHeading'],
    emits: ['started'],
    setup() {
      return () => h('div', { class: 'stub-business-form' }, '业务表单');
    },
  });
  return {
    resolveBusinessStartForm: (path?: null | string) =>
      path && path.includes('/leave/') ? StubBusinessForm : undefined,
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
          openTaskList,
        },
      },
    },
  });
}

function buttonByText(wrapper: ReturnType<typeof render>, text: string) {
  return wrapper
    .findAll('button')
    .find((button) => button.text().includes(text));
}

/** 精确匹配按钮文案，避免「发起」命中「我发起的」统计按钮。 */
function exactButton(wrapper: ReturnType<typeof render>, text: string) {
  return wrapper
    .findAll('button')
    .find(
      (button) =>
        button.text().replace(/\s+/g, '') === text.replace(/\s+/g, ''),
    );
}

async function openOnline(wrapper: ReturnType<typeof render>) {
  await buttonByText(wrapper, '请假申请')?.trigger('click');
  await flushPromises();
}

beforeEach(() => {
  vi.clearAllMocks();
  localStorage.clear();
  state.route = reactive({ query: {} });
  state.renderer.getData.mockReturnValue({ leaveDays: 1 });
  state.renderer.validate.mockResolvedValue(true);
  api.loadOnlineForm.mockResolvedValue({
    form: {
      formContent: '{}',
      formName: '请假表单',
      startContext: {
        designRevision: '7',
        formVersionId: '9007199254740998',
      },
    },
  });
  api.startOnline.mockResolvedValue({ instanceId: '7000000000000000001' });
});

describe('共享发起中心（重构后）', () => {
  it('点击在线表单卡片才加载详情，提交携带详情修订号', async () => {
    const wrapper = render([online]);
    await flushPromises();
    expect(api.loadOnlineForm).not.toHaveBeenCalled();

    await openOnline(wrapper);
    expect(api.loadOnlineForm).toHaveBeenCalledWith('9007199254740992');
    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(true);

    await exactButton(wrapper, '发起')?.trigger('click');
    await flushPromises();

    expect(state.renderer.waitForUploads).toHaveBeenCalledOnce();
    expect(state.renderer.validate).toHaveBeenCalledOnce();
    expect(api.startOnline).toHaveBeenCalledWith(
      {
        businessTitle: expect.stringContaining('请假申请'),
        definitionId: '9007199254740992',
        expectedRevision: '7',
        formData: { leaveDays: 1 },
      },
      {
        idempotencyKey: expect.stringMatching(
          /^mud-workflow:start:9007199254740992:.+$/,
        ),
      },
    );
  });

  it('失败重试复用同一幂等键，成功后再发起换新键', async () => {
    api.startOnline.mockRejectedValueOnce(new Error('网络断开'));
    const wrapper = render([online]);
    await flushPromises();
    await openOnline(wrapper);

    await exactButton(wrapper, '发起')?.trigger('click');
    await flushPromises();
    const firstKey = api.startOnline.mock.calls[0]?.[1]?.idempotencyKey;

    await exactButton(wrapper, '发起')?.trigger('click');
    await flushPromises();
    const retryKey = api.startOnline.mock.calls[1]?.[1]?.idempotencyKey;
    expect(retryKey).toBe(firstKey);

    await exactButton(wrapper, '再发起一条')?.trigger('click');
    await flushPromises();
    await exactButton(wrapper, '发起')?.trigger('click');
    await flushPromises();
    const nextKey = api.startOnline.mock.calls[2]?.[1]?.idempotencyKey;
    expect(nextKey).toBeTruthy();
    expect(nextKey).not.toBe(firstKey);
  });

  it('成功后停留抽屉展示实例号，不硬编码跳转任何任务路由', async () => {
    const wrapper = render([online]);
    await flushPromises();
    await openOnline(wrapper);
    await exactButton(wrapper, '发起')?.trigger('click');
    await flushPromises();

    expect(wrapper.text()).toContain('发起成功');
    expect(wrapper.text()).toContain('7000000000000000001');
    expect(state.router.push).not.toHaveBeenCalled();
    expect(
      JSON.parse(localStorage.getItem('workflow-test:start:usage') ?? '{}')[
        online.definitionId
      ].count,
    ).toBe(1);

    await exactButton(wrapper, '查看待办')?.trigger('click');
    expect(openTaskList).toHaveBeenCalledWith('waiting');
  });

  it('详情缺少修订号时阻断提交并提示刷新', async () => {
    api.loadOnlineForm.mockResolvedValueOnce({
      form: { formContent: '{}', formName: '请假表单' },
    });
    const wrapper = render([online]);
    await flushPromises();
    await openOnline(wrapper);
    await exactButton(wrapper, '发起')?.trigger('click');
    await flushPromises();

    expect(api.startOnline).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('流程信息已过期');
  });

  it('修订冲突时保留输入、刷新列表与详情', async () => {
    api.startOnline.mockRejectedValueOnce(
      new BusinessException(
        601,
        '流程定义已被其他操作修改，请刷新后重试',
        'WORKFLOW_REVISION_CONFLICT',
      ),
    );
    const wrapper = render([online]);
    await flushPromises();
    await openOnline(wrapper);
    await exactButton(wrapper, '发起')?.trigger('click');
    await flushPromises();

    expect(api.list).toHaveBeenCalledTimes(2);
    expect(api.loadOnlineForm).toHaveBeenCalledTimes(2);
    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(true);
  });

  it('权限收回时关闭抽屉并刷新列表', async () => {
    api.list.mockResolvedValueOnce([online]).mockResolvedValueOnce([]);
    api.loadOnlineForm.mockRejectedValueOnce(
      new BusinessException(403, '无权发起该流程'),
    );
    const wrapper = render([online]);
    await flushPromises();
    await openOnline(wrapper);

    expect(api.list).toHaveBeenCalledTimes(2);
    expect(wrapper.text()).toContain('暂无可发起的流程');
    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(false);
  });

  it('已登记业务表单点击后在抽屉内发起，不跳转业务页面', async () => {
    const business = {
      ...online,
      formPath: '/workflow/leave/start',
      formType: 1,
    };
    const wrapper = render([business]);
    await flushPromises();

    await openOnline(wrapper);
    expect(api.loadOnlineForm).not.toHaveBeenCalled();
    expect(state.router.push).not.toHaveBeenCalled();
    expect(wrapper.findComponent({ name: 'StubBusinessForm' }).exists()).toBe(
      true,
    );
  });

  it('未登记业务表单回退受信路由跳转', async () => {
    const business = {
      ...online,
      formPath: '/workflow/unknown/start',
      formType: 1,
    };
    const wrapper = render([business]);
    await flushPromises();

    await openOnline(wrapper);
    expect(state.router.push).toHaveBeenCalledWith({
      path: '/workflow/leave/start',
      query: {
        definitionId: '9007199254740992',
        flowCode: 'demo_leave',
        from: 'start-center',
      },
    });
    expect(
      buttonByText(wrapper, '请假申请')?.attributes('disabled'),
    ).toBeUndefined();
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

    await search?.setValue('不存在的流程');
    expect(wrapper.text()).toContain('没有匹配的流程');
  });

  it('发现本地草稿时三选：继续填写 / 删除草稿', async () => {
    localStorage.setItem(
      `workflow-test:start:draft:${online.definitionId}:${online.formId}`,
      JSON.stringify({
        title: '旧草稿标题',
        formData: { leaveDays: 3 },
        updatedAt: Date.now(),
        formVersionId: '9007199254740998',
      }),
    );
    const wrapper = render([online]);
    await flushPromises();
    await openOnline(wrapper);

    expect(wrapper.text()).toContain('发现未提交的本地草稿');
    await exactButton(wrapper, '继续填写')?.trigger('click');
    await flushPromises();
    expect(
      wrapper.findComponent({ name: 'FormRender' }).props('modelValue'),
    ).toEqual({ leaveDays: 3 });
  });

  it('旧版本草稿先确认二选一，按新版本继续才恢复数据', async () => {
    const draftKey = `workflow-test:start:draft:${online.definitionId}:${online.formId}`;
    localStorage.setItem(
      draftKey,
      JSON.stringify({
        title: '旧版本草稿',
        formData: { leaveDays: 4 },
        updatedAt: Date.now(),
        formVersionId: 'stale-version',
      }),
    );
    const wrapper = render([online]);
    await flushPromises();
    await openOnline(wrapper);
    expect(wrapper.text()).toContain('发现未提交的本地草稿');

    await exactButton(wrapper, '继续填写')?.trigger('click');
    await flushPromises();
    expect(wrapper.text()).toContain('旧版本草稿处理');
    expect(exactButton(wrapper, '按新版本继续')).toBeTruthy();
    expect(exactButton(wrapper, '清空重填')).toBeTruthy();
    expect(
      wrapper.findComponent({ name: 'FormRender' }).props('modelValue'),
    ).toEqual({});

    await exactButton(wrapper, '按新版本继续')?.trigger('click');
    await flushPromises();
    expect(
      wrapper.findComponent({ name: 'FormRender' }).props('modelValue'),
    ).toEqual({ leaveDays: 4 });
  });

  it('旧版本草稿选择清空重填时删除草稿且不恢复旧数据', async () => {
    const draftKey = `workflow-test:start:draft:${online.definitionId}:${online.formId}`;
    localStorage.setItem(
      draftKey,
      JSON.stringify({
        title: '旧版本草稿',
        formData: { leaveDays: 4 },
        updatedAt: Date.now(),
        formVersionId: 'stale-version',
      }),
    );
    const wrapper = render([online]);
    await flushPromises();
    await openOnline(wrapper);
    await exactButton(wrapper, '继续填写')?.trigger('click');
    await flushPromises();
    await exactButton(wrapper, '清空重填')?.trigger('click');
    await flushPromises();

    expect(wrapper.text()).not.toContain('旧版本草稿处理');
    expect(
      wrapper.findComponent({ name: 'FormRender' }).props('modelValue'),
    ).toEqual({});
    expect(localStorage.getItem(draftKey)).toBeNull();
  });

  it('深链 definitionId 自动打开在线表单', async () => {
    state.route.query.definitionId = online.definitionId;
    const wrapper = render([online]);
    await flushPromises();

    expect(api.loadOnlineForm).toHaveBeenCalledWith(online.definitionId);
    expect(wrapper.findComponent({ name: 'FormRender' }).exists()).toBe(true);
  });

  it('深链未命中时提示并保留列表', async () => {
    state.route.query.definitionId = '404040404';
    const wrapper = render([online]);
    await flushPromises();

    expect(state.message.warning).toHaveBeenCalledWith(
      expect.stringContaining('未找到指定的可发起流程'),
    );
    expect(wrapper.text()).toContain('请假申请');
    expect(api.loadOnlineForm).not.toHaveBeenCalled();
  });

  it('列表为空时展示明确空态', async () => {
    const wrapper = render([]);
    await flushPromises();

    expect(wrapper.text()).toContain('暂无可发起的流程');
    expect(api.loadOnlineForm).not.toHaveBeenCalled();
  });
});
