import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import StartScopeModal from '../start-scope-modal.vue';

const state = vi.hoisted(() => ({
  messageError: vi.fn(),
  modalOptions: null as any,
  modalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    lock: vi.fn(),
    modalLoading: vi.fn(),
  },
  userOptions: [{ label: '张三(zhangsan)', value: '9007199254740993' }],
  userLoadByIds: vi.fn(),
}));

const api = vi.hoisted(() => ({
  getFlowStartScope: vi.fn(),
  saveFlowStartScope: vi.fn(),
}));

vi.mock('@/api/workflow/start-scope', () => ({
  getFlowStartScope: api.getFlowStartScope,
  saveFlowStartScope: api.saveFlowStartScope,
}));
vi.mock('@/api/system/role', () => ({
  roleOptionSelect: vi
    .fn()
    .mockResolvedValue([{ roleId: 42, roleName: '部门负责人' }]),
}));
vi.mock('@/api/system/user', () => ({
  getDeptTree: vi
    .fn()
    .mockResolvedValue([{ id: 510, label: '研发部', children: [] }]),
}));
vi.mock('@/views/system/business-app/user-options', () => ({
  useUserOptions: () => ({
    loadByIds: state.userLoadByIds,
    loading: { value: false },
    options: { value: state.userOptions },
    search: vi.fn(),
  }),
}));
vi.mock('@/utils/popup', () => ({
  useBeforeCloseDiff: () => ({
    markInitialized: vi.fn(),
    onBeforeClose: vi.fn(),
    resetInitialized: vi.fn(),
  }),
}));
vi.mock('@/components', () => ({
  useVbenModal: (options: any) => {
    state.modalOptions = options;
    return [
      {
        name: 'BasicModal',
        inheritAttrs: false,
        props: ['title'],
        setup(_: unknown, { slots }: any) {
          return () => slots.default?.();
        },
      },
      state.modalApi,
    ];
  },
}));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(props: any, { slots }: any) {
      return () =>
        h('div', [props.message, props.description, slots.default?.()]);
    },
  });
  const Empty = passthrough('AntEmpty', ['description']);
  return {
    Alert: passthrough('AntAlert', ['message', 'type']),
    Divider: passthrough('AntDivider'),
    Empty: Object.assign(Empty, { PRESENTED_IMAGE_SIMPLE: 'empty' }),
    message: { error: state.messageError },
    Select: passthrough('AntSelect', ['options', 'placeholder', 'value']),
    Switch: {
      name: 'AntSwitch',
      props: ['checked'],
      emits: ['update:checked'],
      setup: () => () => h('button'),
    },
    Tag: passthrough('AntTag'),
    TreeSelect: passthrough('AntTreeSelect', ['treeData', 'value']),
  };
});

const inheritedCategory = {
  allUsers: false,
  categoryId: '500',
  categoryName: '根分类',
  deptIds: [],
  roleIds: ['42'],
  userIds: ['9007199254740993'],
};

const scope = {
  allUsers: false,
  deptIds: ['510'],
  inherited: [inheritedCategory],
  roleIds: ['42'],
  targetId: '9007199254740992',
  targetType: 1,
  unconfiguredPolicy: 'AdminOnly',
  userIds: ['9007199254740993'],
};

beforeEach(() => {
  vi.clearAllMocks();
  state.modalOptions = null;
  state.modalApi.getData.mockReturnValue({
    id: '9007199254740992',
    target: 'definition',
    title: '发起范围 - 请假',
  });
  api.getFlowStartScope.mockResolvedValue(scope);
  api.saveFlowStartScope.mockResolvedValue(undefined);
  state.userLoadByIds.mockResolvedValue(undefined);
});

async function openModal() {
  const wrapper = mount(StartScopeModal);
  await state.modalOptions.onOpenChange(true);
  await flushPromises();
  return wrapper;
}

describe('发起范围配置弹窗', () => {
  it('展示直接配置与只读分类继承，并按字符串 ID 保存全量范围', async () => {
    const wrapper = await openModal();

    expect(api.getFlowStartScope).toHaveBeenCalledWith(
      'definition',
      '9007199254740992',
    );
    expect(wrapper.text()).toContain('分类继承（只读）');
    expect(wrapper.text()).toContain('根分类');
    expect(wrapper.text()).toContain('角色：部门负责人');
    expect(wrapper.text()).toContain('用户：张三(zhangsan)');

    const roleSelect = wrapper
      .findAllComponents({ name: 'AntSelect' })
      .find((item) => item.props('placeholder') === '选择角色，多选取并集');
    expect(roleSelect).toBeDefined();
    roleSelect?.vm.$emit('update:value', ['42', '43']);
    await state.modalOptions.onConfirm();

    expect(api.saveFlowStartScope).toHaveBeenCalledWith(
      'definition',
      '9007199254740992',
      {
        allUsers: false,
        deptIds: ['510'],
        roleIds: ['42', '43'],
        userIds: ['9007199254740993'],
      },
    );
    expect(state.modalApi.close).toHaveBeenCalledOnce();
  });

  it('开启全员时清空主体并隐藏角色、部门、用户选择', async () => {
    const wrapper = await openModal();

    await wrapper
      .findComponent({ name: 'AntSwitch' })
      .vm.$emit('update:checked', true);
    expect(wrapper.findAllComponents({ name: 'AntSelect' })).toHaveLength(0);
    expect(wrapper.findComponent({ name: 'AntTreeSelect' }).exists()).toBe(
      false,
    );

    await state.modalOptions.onConfirm();
    expect(api.saveFlowStartScope).toHaveBeenCalledWith(
      'definition',
      '9007199254740992',
      { allUsers: true, deptIds: [], roleIds: [], userIds: [] },
    );
  });

  it('快速重开时丢弃旧目标响应，并按本次打开快照保存', async () => {
    let resolveFirst!: (value: typeof scope) => void;
    const firstResponse = new Promise<typeof scope>((resolve) => {
      resolveFirst = resolve;
    });
    const secondScope = {
      ...scope,
      inherited: [{ ...inheritedCategory, categoryName: '新分类' }],
      roleIds: ['43'],
      targetId: '9007199254740994',
    };
    api.getFlowStartScope
      .mockReturnValueOnce(firstResponse)
      .mockResolvedValueOnce(secondScope);
    const wrapper = mount(StartScopeModal);

    state.modalApi.getData.mockReturnValue({
      id: '9007199254740992',
      target: 'definition',
      title: '第一个流程',
    });
    const firstOpen = state.modalOptions.onOpenChange(true);
    state.modalApi.getData.mockReturnValue({
      id: '9007199254740994',
      target: 'definition',
      title: '第二个流程',
    });
    await state.modalOptions.onOpenChange(true);
    await flushPromises();
    expect(wrapper.text()).toContain('新分类');

    resolveFirst({
      ...scope,
      inherited: [{ ...inheritedCategory, categoryName: '旧分类' }],
    });
    await firstOpen;
    await flushPromises();

    expect(wrapper.text()).toContain('新分类');
    expect(wrapper.text()).not.toContain('旧分类');
    await state.modalOptions.onConfirm();
    expect(api.saveFlowStartScope).toHaveBeenCalledWith(
      'definition',
      '9007199254740994',
      expect.objectContaining({ roleIds: ['43'] }),
    );
  });

  it('空直接范围明确提示删除配置后的生效策略', async () => {
    api.getFlowStartScope.mockResolvedValue({
      ...scope,
      deptIds: [],
      inherited: [],
      roleIds: [],
      unconfiguredPolicy: 'Everyone',
      userIds: [],
    });
    const wrapper = await openModal();

    expect(wrapper.text()).toContain('所有具备发起权限的用户可发起');
    expect(wrapper.text()).toContain('保存后删除本层级配置');
    expect(wrapper.text()).toContain('没有直接配置或分类继承规则');
  });
});
