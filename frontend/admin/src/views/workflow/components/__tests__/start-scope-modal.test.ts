import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import StartScopeModal from '../start-scope-modal.vue';

const state = vi.hoisted(() => ({
  modalOptions: null as any,
  modalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    lock: vi.fn(),
  },
  messageError: vi.fn(),
}));

const api = vi.hoisted(() => ({
  getFlowStartScope: vi.fn(),
  saveFlowStartScope: vi.fn(),
}));

vi.mock('@/api/workflow/start-scope', () => ({
  getFlowStartScope: api.getFlowStartScope,
  saveFlowStartScope: api.saveFlowStartScope,
}));
vi.mock('@/locales', () => ({
  $t: (key: string) =>
    key === 'pages.workflow.startScope.title' ? '发起权限' : key,
}));
vi.mock('@/components', async () => {
  const { h } = await import('vue');
  const BasicModal = {
    name: 'BasicModal',
    props: ['title'],
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  };
  return {
    useVbenModal: (options: any) => {
      state.modalOptions = options;
      return [BasicModal, state.modalApi];
    },
  };
});
vi.mock('@/components/resource-grant', async () => {
  const { defineComponent, h } = await import('vue');
  const ResourceGrantEditor = defineComponent({
    name: 'ResourceGrantEditor',
    props: ['descriptor', 'config', 'error', 'loading', 'readonly'],
    setup(_: unknown, { expose }: any) {
      expose({
        getItems: () => [{ actions: '1', subjectId: '0', subjectType: 1 }],
        validate: () => null,
      });
      return () => h('div', { class: 'grant-editor' });
    },
  });
  return { ResourceGrantEditor };
});
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));
vi.mock('@/hooks/use-resource-grant-schema', () => ({
  useResourceGrantSchema: vi.fn(() => ({
    error: { value: '' },
    load: vi.fn(),
    loading: { value: false },
    schema: { value: null },
  })),
}));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    message: { error: state.messageError },
    Alert: { name: 'Alert', setup: () => () => h('div') },
    Button: { name: 'Button', setup: () => () => h('div') },
    Checkbox: { name: 'Checkbox', setup: () => () => h('div') },
    Empty: { name: 'Empty', setup: () => () => h('div') },
    Select: { name: 'Select', setup: () => () => h('div') },
    Spin: { name: 'Spin', setup: () => () => h('div') },
    Tag: { name: 'Tag', setup: () => () => h('div') },
  };
});
vi.mock('@/api/system/role', () => ({
  roleOptionSelect: vi.fn().mockResolvedValue([]),
}));
vi.mock('@/api/system/user', () => ({
  getDeptTree: vi.fn().mockResolvedValue([]),
  userList: vi.fn().mockResolvedValue({ rows: [], total: 0 }),
}));

beforeEach(() => {
  vi.clearAllMocks();
  state.modalApi.getData.mockReturnValue({
    id: '9007199254740992',
    name: '请假',
    target: 'definition',
  });
  api.getFlowStartScope.mockResolvedValue({
    inherited: [
      {
        groupId: '500',
        groupName: '根分类',
        items: [{ actions: '1', subjectId: '42', subjectType: 4 }],
      },
    ],
    items: [],
    resourceId: '9007199254740992',
    resourceType: 'workflow:definition',
    version: 0,
  });
  api.saveFlowStartScope.mockResolvedValue(0);
});

describe('发起授权弹窗', () => {
  it('加载定义授权并按统一 payload 保存', async () => {
    mount(StartScopeModal);
    await state.modalOptions.onOpenChange(true);
    await flushPromises();

    expect(api.getFlowStartScope).toHaveBeenCalledWith(
      'definition',
      '9007199254740992',
    );

    await state.modalOptions.onConfirm();
    await flushPromises();

    expect(api.saveFlowStartScope).toHaveBeenCalledWith(
      'definition',
      '9007199254740992',
      {
        items: [{ actions: '1', subjectId: '0', subjectType: 1 }],
        version: 0,
      },
    );
    expect(state.modalApi.close).toHaveBeenCalledOnce();
  });

  it('保存失败时给出页内错误与提示，且不关闭弹窗', async () => {
    api.saveFlowStartScope.mockRejectedValue(new Error('无权设置发起范围'));

    mount(StartScopeModal);
    await state.modalOptions.onOpenChange(true);
    await flushPromises();

    await state.modalOptions.onConfirm();
    await flushPromises();

    expect(state.messageError).toHaveBeenCalledWith('无权设置发起范围');
    expect(state.modalApi.close).not.toHaveBeenCalled();
  });
});
