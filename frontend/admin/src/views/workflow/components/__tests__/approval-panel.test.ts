import { config, flushPromises, shallowMount } from '@vue/test-utils';
import { defineComponent } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ApprovalPanel from '../approval-panel.vue';

// shallowMount 默认不渲染子组件插槽，需展开 Card 才能检查底部操作栏与详情区
config.global.renderStubDefaultSlot = true;

const api = vi.hoisted(() => ({
  executeHisLoad: vi.fn(),
  executeInstance: vi.fn(),
  executeLoad: vi.fn(),
  flowInfo: vi.fn(),
  getTaskByTaskId: vi.fn(),
}));

vi.mock('@/api/workflow/designer', () => ({
  executeHisLoad: api.executeHisLoad,
  executeInstance: api.executeInstance,
  executeLoad: api.executeLoad,
}));
vi.mock('@/api/workflow/instance', () => ({ flowInfo: api.flowInfo }));
vi.mock('@/api/workflow/task', () => ({
  getTaskByTaskId: api.getTaskByTaskId,
}));
vi.mock('@/components', () => ({
  Fallback: { name: 'Fallback', render: () => null },
  VbenAvatar: { name: 'VbenAvatar', render: () => null },
}));
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));
vi.mock('@/utils', () => ({ cn: (...values: string[]) => values.join(' ') }));
vi.mock('@/utils/render', () => ({ renderDict: () => () => null }));
vi.mock('@vueuse/core', () => ({
  useClipboard: () => ({ copy: vi.fn() }),
}));
vi.mock('@/views/workflow/components/actions', () => ({
  FlowActions: {
    name: 'FlowActions',
    props: ['onlineForm', 'taskVersion'],
    render: () => null,
  },
}));
vi.mock('@/views/workflow/components/approval-details.vue', () => ({
  default: {
    name: 'ApprovalDetails',
    props: ['onlineForm'],
    render: () => null,
  },
}));
vi.mock('@/views/workflow/components/flow-preview.vue', () => ({
  default: { name: 'FlowPreview', render: () => null },
}));

const TabsStub = defineComponent({
  name: 'TabsStub',
  props: ['items'],
  setup(props) {
    return () => props.items?.[0]?.content ?? null;
  },
});

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((done) => {
    resolve = done;
  });
  return { promise, resolve };
}

function abortable<T>(promise: Promise<T>) {
  return Object.assign(promise, { abort: vi.fn() });
}

function createTask(id: string) {
  return {
    id,
    businessId: `business-${id}`,
    businessTitle: `任务 ${id}`,
    buttonList: [],
    categoryName: '测试分类',
    createByName: '测试人',
    createTime: '2026-11-24 10:00:00',
    flowName: '测试流程',
    flowStatus: 'waiting',
    formCustom: 'Y',
  } as any;
}

beforeEach(() => {
  vi.clearAllMocks();
  api.getTaskByTaskId.mockImplementation(() =>
    abortable(Promise.resolve({ buttonList: [] })),
  );
});

describe('ApprovalPanel 任务切换', () => {
  it.each([
    ['approve', api.executeLoad],
    ['finish', api.executeHisLoad],
    ['myself', api.executeInstance],
  ] as const)(
    '%s 类型忽略旧任务的在线表单和流程信息响应',
    async (type, execute) => {
      const oldId = '9007199254740992';
      const newId = '9007199254740993';
      const oldTask = createTask(oldId);
      const newTask = createTask(newId);
      const oldFlow = deferred<any>();
      const newFlow = deferred<any>();
      const oldForm = deferred<any>();
      const newForm = deferred<any>();
      const oldFlowRequest = abortable(oldFlow.promise);
      const newFlowRequest = abortable(newFlow.promise);
      api.flowInfo
        .mockReturnValueOnce(oldFlowRequest)
        .mockReturnValueOnce(newFlowRequest);
      execute
        .mockReturnValueOnce(oldForm.promise)
        .mockReturnValueOnce(newForm.promise);

      const wrapper = shallowMount(ApprovalPanel, {
        props: { task: oldTask, type },
        global: { stubs: { ATabs: TabsStub } },
      });
      await flushPromises();
      expect(execute).toHaveBeenNthCalledWith(1, oldId);

      await wrapper.setProps({ task: newTask });
      expect(oldFlowRequest.abort).toHaveBeenCalledOnce();
      // 切换瞬间旧流程信息已失效，详情区不渲染任何旧表单
      expect(wrapper.findComponent({ name: 'ApprovalDetails' }).exists()).toBe(
        false,
      );

      newFlow.resolve({ instanceId: 'new-instance' });
      newForm.resolve({ form: { rule: ['new-form'] } });
      await flushPromises();

      expect(
        wrapper.findComponent({ name: 'FlowActions' }).props('onlineForm'),
      ).toBeDefined();
      const details = wrapper.findComponent({ name: 'ApprovalDetails' });
      expect(details.props('onlineForm')).toEqual({
        form: { rule: ['new-form'] },
      });
      expect(wrapper.findComponent(TabsStub).vm.$.vnode.key).toBe(newId);

      oldFlow.resolve({ instanceId: 'old-instance' });
      oldForm.resolve({ form: { rule: ['old-form'] } });
      await flushPromises();

      expect(
        wrapper.findComponent({ name: 'ApprovalDetails' }).props('onlineForm'),
      ).toEqual({ form: { rule: ['new-form'] } });
      expect(execute).toHaveBeenNthCalledWith(2, newId);
    },
  );

  it('审批类型把任务详情中的 taskVersion 透传给 FlowActions', async () => {
    api.getTaskByTaskId.mockImplementation(() =>
      abortable(Promise.resolve({ buttonList: [], taskVersion: 12 })),
    );
    api.flowInfo.mockImplementation(() =>
      abortable(Promise.resolve({ instanceId: 'instance-1', list: [] })),
    );
    const businessTask = { ...createTask('task-version'), formCustom: 'N' };
    const wrapper = shallowMount(ApprovalPanel, {
      props: { task: businessTask, type: 'approve' },
      global: { stubs: { ATabs: TabsStub } },
    });
    await flushPromises();

    const actions = wrapper.findComponent({ name: 'FlowActions' });
    expect(actions.exists()).toBe(true);
    expect(actions.props('taskVersion')).toBe(12);

    api.flowInfo.mockImplementation(() =>
      abortable(Promise.resolve({ instanceId: 'instance-2', list: [] })),
    );
    const other = shallowMount(ApprovalPanel, {
      props: { task: createTask('myself-version'), type: 'myself' },
      global: { stubs: { ATabs: TabsStub } },
    });
    await flushPromises();
    expect(
      other.findComponent({ name: 'FlowActions' }).props('taskVersion'),
    ).toBeUndefined();

    // 流程监控的认领同样需要版本做乐观锁
    api.flowInfo.mockImplementation(() =>
      abortable(Promise.resolve({ instanceId: 'instance-3', list: [] })),
    );
    const admin = shallowMount(ApprovalPanel, {
      props: { task: createTask('admin-version'), type: 'admin' },
      global: { stubs: { ATabs: TabsStub } },
    });
    await flushPromises();
    expect(
      admin.findComponent({ name: 'FlowActions' }).props('taskVersion'),
    ).toBe(12);
  });
});
