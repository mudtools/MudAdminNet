import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { workflowContextKey } from '../../context.js';
import WorkflowDetailPanel from '../WorkflowDetailPanel.vue';

vi.mock('antdv-next', async () => {
  const { h: build } = await import('vue');
  const passthrough = (name: string) => ({
    name,
    setup(_: unknown, { slots }: any) {
      return () => build('div', slots.default?.());
    },
  });
  const Empty: any = passthrough('AntEmpty');
  Empty.PRESENTED_IMAGE_SIMPLE = 'simple';
  return {
    Alert: {
      name: 'AntAlert',
      props: ['message'],
      setup(props: any) {
        return () => build('div', { class: 'alert' }, props.message);
      },
    },
    Button: {
      name: 'AntButton',
      setup(_: unknown, { attrs, slots }: any) {
        return () => build('button', attrs, slots.default?.());
      },
    },
    Descriptions: passthrough('AntDescriptions'),
    Empty,
    Spin: passthrough('AntSpin'),
    Tag: passthrough('AntTag'),
  };
});
vi.mock('../WorkflowTaskActions.vue', () => ({
  default: {
    name: 'WorkflowTaskActions',
    props: ['executionForm', 'formData', 'task', 'variables'],
    setup: () => () => h('div', { class: 'task-actions-stub' }),
  },
}));
vi.mock('../WorkflowReadonlyForm.vue', () => ({
  default: {
    name: 'WorkflowReadonlyForm',
    props: ['projection'],
    setup: () => () => h('div', { class: 'readonly-form-stub' }),
  },
}));
vi.mock('../WorkflowTimeline.vue', () => ({
  default: {
    name: 'WorkflowTimeline',
    props: ['items'],
    setup: () => () => h('div', { class: 'timeline-stub' }),
  },
}));

const api = vi.hoisted(() => ({
  flowInfo: vi.fn(),
  getTask: vi.fn(),
  loadForm: vi.fn(),
}));

const item = {
  businessId: 'biz-1',
  createByName: '张三',
  createTime: '2026-11-24 10:00:00',
  flowName: '请假申请',
  flowStatus: 'waiting',
  formCustom: 'Y',
  id: 'task-1',
} as any;

const executionForm = {
  data: { detail: '快照值' },
  fieldPermissions: { detail: 'editable' },
  form: { formContent: '{"rule":[]}', formName: '请假表单' },
};
const taskDetail = {
  buttonList: ['back', 'copy'],
  flowStatus: 'waiting',
  formCustom: 'Y',
  id: 'task-1',
  nodeType: 1,
  taskVersion: 3,
};

beforeEach(() => {
  vi.clearAllMocks();
  api.flowInfo.mockResolvedValue({ list: [] });
  api.getTask.mockResolvedValue(taskDetail);
  api.loadForm.mockResolvedValue(executionForm);
});

describe('WorkflowDetailPanel 在线表单透传', () => {
  it('把已加载的执行表单与表单数据传给任务操作区', async () => {
    const wrapper = mount(WorkflowDetailPanel, {
      props: { item, panel: 'waiting' },
      global: {
        provide: {
          [workflowContextKey]: {
            api: { task: api },
            hasAccess: () => true,
          },
        },
      },
    });
    await flushPromises();

    expect(api.loadForm).toHaveBeenCalledWith('task', 'task-1');
    const actions = wrapper.findComponent({ name: 'WorkflowTaskActions' });
    expect(actions.exists()).toBe(true);
    expect(actions.props('executionForm')).toEqual(executionForm);
    expect(actions.props('formData')).toEqual({ detail: '快照值' });
    expect(actions.props('task')?.taskVersion).toBe(3);
  });
});
