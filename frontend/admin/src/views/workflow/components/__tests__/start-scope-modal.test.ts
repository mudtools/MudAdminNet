import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import StartScopeModal from '../start-scope-modal.vue';

const i18n = vi.hoisted(() => {
  const messages: Record<string, string> = {
    'pages.workflow.startScope.allUsers': '全员可发起',
    'pages.workflow.startScope.allUsersTip':
      '开启后不能同时指定角色、部门或用户',
    'pages.workflow.startScope.dept': '部门',
    'pages.workflow.startScope.deptPlaceholder': '选择部门，包含下级部门',
    'pages.workflow.startScope.emptyScope':
      '直接范围为空：保存后删除本层级配置，再按默认策略或分类继承生效。',
    'pages.workflow.startScope.inherited': '分类继承（只读）',
    'pages.workflow.startScope.inheritedEmpty': '没有命中的分类继承规则',
    'pages.workflow.startScope.inheritedNone': '没有直接配置或分类继承规则',
    'pages.workflow.startScope.inheritedTip':
      '分类继承与直接配置取并集；修改继承规则请前往流程分类页面。',
    'pages.workflow.startScope.policyAdminOnly':
      '未配置直接范围且未命中分类范围时，仅超级管理员可发起。',
    'pages.workflow.startScope.policyEveryone':
      '未配置直接范围且未命中分类范围时，所有具备发起权限的用户可发起。',
    'pages.workflow.startScope.role': '角色',
    'pages.workflow.startScope.rolePlaceholder': '选择角色，多选取并集',
    'pages.workflow.startScope.scopeDept': '部门：{names}',
    'pages.workflow.startScope.scopeEveryone': '全员',
    'pages.workflow.startScope.scopeNone': '未配置',
    'pages.workflow.startScope.scopePartSeparator': '；',
    'pages.workflow.startScope.scopeRole': '角色：{names}',
    'pages.workflow.startScope.scopeSeparator': '、',
    'pages.workflow.startScope.scopeUser': '用户：{names}',
    'pages.workflow.startScope.selectUsers': '选择人员',
    'pages.workflow.startScope.title': '发起权限',
    'pages.workflow.startScope.unnamedCategory': '未命名分类',
    'pages.workflow.startScope.user': '用户',
    'pages.workflow.startScope.userEmpty': '未选择用户',
  };
  return {
    $t: (key: string, params?: Record<string, unknown>) => {
      const text = messages[key] ?? key;
      return params
        ? text.replace(/\{(\w+)\}/g, (_match, name: string) =>
            String(params[name] ?? ''),
          )
        : text;
    },
  };
});

const state = vi.hoisted(() => ({
  messageError: vi.fn(),
  modalOptions: null as any,
  modalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    lock: vi.fn(),
    modalLoading: vi.fn(),
  },
  userSelectApi: { open: vi.fn(), setData: vi.fn() },
}));

const api = vi.hoisted(() => ({
  getFlowStartScope: vi.fn(),
  saveFlowStartScope: vi.fn(),
}));

const userApi = vi.hoisted(() => ({
  getDeptTree: vi.fn(),
  userList: vi.fn(),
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
  getDeptTree: userApi.getDeptTree,
  userList: userApi.userList,
}));
vi.mock('@/components/dept-tree-select', () => ({
  DeptTreeSelect: {
    name: 'DeptTreeSelect',
    props: ['api', 'multiple', 'placeholder', 'value', 'values'],
    emits: ['update:values'],
    template: '<div class="dept-tree-select" />',
  },
}));
vi.mock('../user-select-modal.vue', () => ({
  default: {
    name: 'UserSelectModal',
    props: ['modalTitle'],
    emits: ['finish'],
    template: '<div class="user-select-modal" />',
  },
}));
vi.mock('@/locales', () => ({
  $t: i18n.$t,
}));
vi.mock('@mud/foundation', () => ({
  FORM_LABEL_COL: { style: { width: '100px' } },
}));
vi.mock('@/utils/popup', () => ({
  useBeforeCloseDiff: () => ({
    markInitialized: vi.fn(),
    onBeforeClose: vi.fn(),
    resetInitialized: vi.fn(),
  }),
}));
vi.mock('@/components', async () => {
  const { h } = await import('vue');
  const BasicModal = {
    name: 'BasicModal',
    inheritAttrs: false,
    props: ['title'],
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  };
  const UserSelectStub = {
    name: 'UserSelectModalSlot',
    setup: () => () => h('div'),
  };
  return {
    useVbenModal: (options: any) => {
      // 选人弹窗通过 connectedComponent 注册，不应覆盖主弹窗的 options
      if (options?.connectedComponent) {
        return [UserSelectStub, state.userSelectApi];
      }
      state.modalOptions = options;
      return [BasicModal, state.modalApi];
    },
  };
});
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(props: any, { slots }: any) {
      return () =>
        h('div', [
          props.label,
          props.message,
          props.description,
          props.extra,
          props.header,
          slots.default?.(),
        ]);
    },
  });
  const Empty = passthrough('AntEmpty', ['description']);
  return {
    Alert: passthrough('AntAlert', ['message', 'type']),
    Button: passthrough('AntButton'),
    Collapse: passthrough('AntCollapse', ['defaultActiveKey']),
    CollapsePanel: passthrough('AntCollapsePanel', ['header']),
    Empty: Object.assign(Empty, { PRESENTED_IMAGE_SIMPLE: 'empty' }),
    Form: passthrough('AntForm', ['labelCol', 'model']),
    FormItem: passthrough('AntFormItem', ['extra', 'label', 'name']),
    message: { error: state.messageError },
    Select: passthrough('AntSelect', ['options', 'placeholder', 'value']),
    Switch: {
      name: 'AntSwitch',
      props: ['checked'],
      emits: ['update:checked'],
      setup: () => () => h('button'),
    },
    Tag: passthrough('AntTag'),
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
    name: '请假',
    target: 'definition',
  });
  api.getFlowStartScope.mockResolvedValue(scope);
  api.saveFlowStartScope.mockResolvedValue(undefined);
  userApi.getDeptTree.mockResolvedValue([
    { children: [], id: 510, label: '研发部' },
  ]);
  userApi.userList.mockResolvedValue({
    rows: [
      {
        nickName: '张三',
        userId: '9007199254740993',
        userName: 'zhangsan',
      },
    ],
    total: 1,
  });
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
    expect(wrapper.findComponent({ name: 'BasicModal' }).props('title')).toBe(
      '发起权限 - 请假',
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

  it('部门选择器启用多选，并按字符串数组回填与保存', async () => {
    const wrapper = await openModal();

    const deptSelect = wrapper.findComponent({ name: 'DeptTreeSelect' });
    expect(deptSelect.exists()).toBe(true);
    // 回归门禁：antdv-next 的 TreeSelect 多选是 multiple 布尔，写成 mode="multiple" 会退化成单选
    expect(deptSelect.props('multiple')).toBe(true);
    expect(deptSelect.props('values')).toEqual(['510']);

    deptSelect.vm.$emit('update:values', ['510', 511]);
    await state.modalOptions.onConfirm();

    expect(api.saveFlowStartScope).toHaveBeenCalledWith(
      'definition',
      '9007199254740992',
      expect.objectContaining({ deptIds: ['510', '511'] }),
    );
  });

  it('开启全员时清空主体并隐藏角色、部门、用户选择', async () => {
    const wrapper = await openModal();

    await wrapper
      .findComponent({ name: 'AntSwitch' })
      .vm.$emit('update:checked', true);
    expect(wrapper.findAllComponents({ name: 'AntSelect' })).toHaveLength(0);
    expect(wrapper.findComponent({ name: 'DeptTreeSelect' }).exists()).toBe(
      false,
    );
    expect(wrapper.findAllComponents({ name: 'AntButton' })).toHaveLength(0);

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
      name: '第一个流程',
      target: 'definition',
    });
    const firstOpen = state.modalOptions.onOpenChange(true);
    state.modalApi.getData.mockReturnValue({
      id: '9007199254740994',
      name: '第二个流程',
      target: 'definition',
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
    expect(wrapper.text()).toContain('未选择用户');
    expect(wrapper.text()).toContain('选择人员');
  });
});
