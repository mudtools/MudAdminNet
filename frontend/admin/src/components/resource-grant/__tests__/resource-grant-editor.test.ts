import type { ResourceAccessSchema } from '@/api/security/resource-grant';

import type { DOMWrapper, VueWrapper } from '@vue/test-utils';

import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ResourceGrantEditor from '../ResourceGrantEditor.vue';

const documentSchema: ResourceAccessSchema = {
  resourceType: 'document',
  displayName: '文档',
  actions: [
    { bit: '1', code: 'view', name: '查看', fallback: 'DataScope' },
    { bit: '2', code: 'download', name: '下载', fallback: 'DataScope' },
    { bit: '4', code: 'edit', name: '编辑', fallback: 'None' },
    { bit: '8', code: 'delete', name: '删除', fallback: 'None' },
    { bit: '16', code: 'share', name: '分享', fallback: 'None' },
  ],
  allowedSubjects: [2, 3, 4],
  grantMode: 'Additive',
  deptMatch: 'SelfAndAncestors',
  ownerBypass: true,
  supportsInheritance: false,
  managePermissionCode: 'document:permission:set',
};

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');

  const SelectMock = defineComponent({
    name: 'SelectMock',
    props: {
      options: { type: Array, default: () => [] },
      value: { type: null, default: undefined },
    },
    emits: ['search', 'update:value'],
    setup(props, { emit }) {
      return () =>
        h(
          'div',
          { class: 'mock-select' },
          (
            props.options as Array<{ label: string; value: number | string }>
          ).map((option) =>
            h(
              'button',
              {
                class: 'mock-option',
                onClick: () => emit('update:value', option.value),
              },
              option.label,
            ),
          ),
        );
    },
  });

  const CheckboxMock = defineComponent({
    name: 'CheckboxMock',
    props: {
      checked: { type: Boolean, default: false },
      disabled: { type: Boolean, default: false },
    },
    emits: ['update:checked'],
    setup(props, { emit, slots }) {
      return () =>
        h(
          'label',
          {
            onClick: () =>
              !props.disabled && emit('update:checked', !props.checked),
          },
          [h('span', props.checked ? 'on' : 'off'), slots.default?.()],
        );
    },
  });

  const ButtonMock = defineComponent({
    name: 'ButtonMock',
    props: { onClick: { type: Function, default: undefined } },
    setup(props, { slots }) {
      return () => h('button', { onClick: props.onClick }, slots.default?.());
    },
  });

  return {
    Alert: { name: 'Alert', setup: () => () => h('div') },
    Button: ButtonMock,
    Checkbox: CheckboxMock,
    Empty: {
      name: 'Empty',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    },
    message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
    Select: SelectMock,
    Spin: {
      name: 'Spin',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    },
    Tag: {
      name: 'Tag',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('span', slots.default?.()),
    },
  };
});
vi.mock('@/api/system/role', () => ({
  roleOptionSelect: vi
    .fn()
    .mockResolvedValue([{ roleId: 7, roleName: '经理' }]),
}));
vi.mock('@/api/system/user', () => ({
  getDeptTree: vi.fn().mockResolvedValue([]),
  userList: vi.fn().mockResolvedValue({
    rows: [
      { userId: 42, userName: 'alice', nickName: 'Alice' },
      { userId: 43, userName: 'bob', nickName: 'Bob' },
    ],
    total: 2,
  }),
}));
// 用户主体已迁移到通用选择器：数据源与字段都换成轻量替身，编辑器本身只验证接线
const selectorMocks = vi.hoisted(() => ({
  resolve: vi.fn(async (keys: string[]) =>
    keys.map((key) => ({
      key,
      label: { 42: 'Alice', 43: 'Bob' }[key] ?? key,
      raw: undefined,
    })),
  ),
  search: vi.fn(async () => ({ rows: [], total: 0 })),
}));
vi.mock('@/components/selectors', () => ({
  createUserSelectorSource: () => ({
    capabilities: { group: true, resolve: true },
    id: 'test-user',
    resolve: selectorMocks.resolve,
    search: selectorMocks.search,
  }),
  userSelectorColumns: () => [{ key: 'label', title: '用户' }],
  userSelectorLabels: () => ({}),
  userStatusOptions: () => [],
}));
vi.mock('@mud/ui/business/selector', () => ({
  SelectorField: {
    name: 'SelectorField',
    props: ['modelValue'],
    emits: ['update:modelValue'],
    setup: () => () => h('div', { class: 'mock-selector-field' }),
  },
}));
vi.mock('@/runtime', () => ({ runtime: { http: {} } }));

function mountEditor(options: {
  config?: any;
  descriptor?: null | ResourceAccessSchema;
  readonly?: boolean;
}): VueWrapper<any> {
  return mount(ResourceGrantEditor, {
    props: {
      // 默认携带一条用户授权，触发编辑器加载用户选项（userList）
      config: options.config ?? {
        inherited: [],
        items: [{ actions: '1', subjectId: '42', subjectType: 2 }],
        resourceId: '42',
        resourceType: 'document',
        version: 1,
      },
      descriptor: options.descriptor ?? documentSchema,
      error: '',
      loading: false,
      readonly: options.readonly ?? false,
    },
  });
}

function required<T>(value: null | T | undefined, message: string): T {
  if (value === null || value === undefined) {
    throw new Error(message);
  }
  return value;
}

async function addRow(wrapper: VueWrapper<any>) {
  const add = wrapper
    .findAll('button')
    .find((button) => button.text() === '添加授权主体');
  await required(add, '添加授权主体按钮未渲染').trigger('click');
  await flushPromises();
}

/** 选择器行（用户）通过 v-model 驱动，其它主体仍走 Select */
const SUBJECT_KEYS: Record<string, string> = {
  Alice: '42',
  Bob: '43',
};

async function pickSubject(row: DOMWrapper<Element>, label: string) {
  const field = row.findComponent({ name: 'SelectorField' });
  if (field.exists()) {
    await field.vm.$emit('update:modelValue', SUBJECT_KEYS[label]);
    await flushPromises();
    return;
  }
  const selects = row.findAll('.mock-select');
  const subjectSelect = required(selects[1], '行内缺少主体选择器');
  // 用户选项文本为 "昵称(账号)" 形式，按前缀匹配
  const option = subjectSelect
    .findAll('.mock-option')
    .find((item) => item.text().startsWith(label));
  await required(option, `未找到主体选项：${label}`).trigger('click');
  await flushPromises();
}

async function pickSubjectType(row: DOMWrapper<Element>, label: string) {
  const typeSelect = required(
    row.findAll('.mock-select')[0],
    '行内缺少类型选择器',
  );
  const option = typeSelect
    .findAll('.mock-option')
    .find((item) => item.text() === label);
  await required(option, `未找到类型选项：${label}`).trigger('click');
  await flushPromises();
}

describe('ResourceGrantEditor', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('按描述符渲染主体类型与动作列', () => {
    const wrapper = mountEditor({});
    const typeSelect = required(
      wrapper.findAll('.mock-select')[0],
      '缺少主体类型选择器',
    );
    const typeOptions = typeSelect.findAll('.mock-option');
    expect(typeOptions.map((option) => option.text())).toEqual([
      '用户',
      '部门',
      '角色',
    ]);
    expect(wrapper.text()).toContain('查看');
    expect(wrapper.text()).toContain('下载');
    expect(wrapper.text()).toContain('编辑');
    expect(wrapper.text()).toContain('删除');
    expect(wrapper.text()).toContain('分享');
    expect(wrapper.text()).toContain('全选');
  });

  it('主体去重与必选校验', async () => {
    const wrapper = mountEditor({});
    await flushPromises();
    await addRow(wrapper);
    await addRow(wrapper);
    expect(wrapper.vm.validate()).toBe('请为每行授权选择主体');

    const rows = wrapper.findAll('.rounded-lg');
    expect(rows).toHaveLength(3);
    await pickSubject(required(rows[1], '缺少第 2 行'), 'Bob');
    await pickSubject(required(rows[2], '缺少第 3 行'), 'Bob');
    expect(wrapper.vm.validate()).toBe('同一主体不能重复配置，请合并动作勾选');

    await pickSubjectType(required(rows[2], '缺少第 3 行'), '角色');
    await pickSubject(required(rows[2], '缺少第 3 行'), '经理');
    expect(wrapper.vm.validate()).toBeNull();

    const items = wrapper.vm.getItems();
    expect(items).toHaveLength(3);
    // 动作位与主体 ID 均以字符串传输，避免 long 精度丢失
    const firstActionBit = required(
      documentSchema.actions[0],
      '描述符缺少动作',
    ).bit;
    const firstItem = required(items[0], '授权项缺失');
    const thirdItem = required(items[2], '授权项缺失');
    expect(String(firstItem.actions)).toBe(String(Number(firstActionBit)));
    expect(typeof firstItem.subjectId).toBe('string');
    expect(typeof thirdItem.subjectId).toBe('string');
    expect(thirdItem.subjectType).toBe(4);
  });

  it('只读态隐藏编辑入口并渲染继承只读区', () => {
    const wrapper = mountEditor({
      config: {
        items: [],
        inherited: [
          {
            groupId: '500',
            groupName: '根分类',
            items: [{ actions: '1', subjectId: '7', subjectType: 4 }],
          },
        ],
      },
      readonly: true,
    });
    expect(wrapper.text()).not.toContain('添加授权主体');
    expect(wrapper.text()).toContain('继承授权（只读）');
    expect(wrapper.text()).toContain('根分类');
    expect(wrapper.text()).toContain(
      '继承授权来自上级分类，需在对应分类上修改。',
    );
  });

  it('描述符未声明可用主体类型时不追加空行', async () => {
    const wrapper = mountEditor({
      descriptor: { ...documentSchema, allowedSubjects: [] },
    });
    await flushPromises();
    const before = wrapper.findAll('.rounded-lg').length;
    await addRow(wrapper);
    expect(wrapper.findAll('.rounded-lg')).toHaveLength(before);
  });

  it('继承授权的用户主体水合完成后响应式显示名称', async () => {
    const wrapper = mountEditor({
      config: {
        items: [],
        inherited: [
          {
            groupId: '500',
            groupName: '根分类',
            items: [{ actions: '1', subjectId: '42', subjectType: 2 }],
          },
        ],
        resourceId: '42',
        resourceType: 'document',
        version: 1,
      },
      readonly: true,
    });
    await vi.waitFor(() => {
      expect(wrapper.text()).toContain('Alice');
    });
  });

  it('批量追加用户时跳过重复项且同批重复只追加一次', async () => {
    const wrapper = mountEditor({});
    await flushPromises();
    const selectors = wrapper.findAllComponents({ name: 'SelectorField' });
    const batchSelector = required(selectors.at(-1), '缺少批量选择用户控件');
    batchSelector.vm.$emit('update:modelValue', ['43', '43']);
    await flushPromises();

    const items = wrapper.vm.getItems();
    expect(items).toHaveLength(2);
    expect(items.map((item: { subjectId: string }) => item.subjectId)).toEqual([
      '42',
      '43',
    ]);
  });

  it('角色或部门选项单侧失败时另一侧仍可用', async () => {
    const roleApi = await import('@/api/system/role');
    const userApi = await import('@/api/system/user');
    vi.mocked(roleApi.roleOptionSelect).mockRejectedValueOnce(
      new Error('role failed'),
    );
    vi.mocked(userApi.getDeptTree).mockResolvedValueOnce([
      { id: 9, label: '研发中心' } as any,
    ]);
    const consoleError = vi
      .spyOn(console, 'error')
      .mockImplementation(() => undefined);
    const wrapper = mountEditor({});
    await flushPromises();

    const rows = wrapper.findAll('.rounded-lg');
    await pickSubjectType(required(rows[0], '缺少第 1 行'), '部门');
    const deptSelect = required(
      wrapper.findAll('.rounded-lg')[0]?.findAll('.mock-select')[1],
      '缺少主体选择器',
    );
    expect(deptSelect.text()).toContain('研发中心');
    consoleError.mockRestore();
  });

  it('限制模式提示限制语义', () => {
    const wrapper = mountEditor({
      descriptor: {
        ...documentSchema,
        grantMode: 'Restrictive',
      },
    });
    expect(wrapper.text()).toContain('限制模式');
  });

  it('config 变化后按返回数据回显行', async () => {
    const wrapper = mountEditor({});
    await wrapper.setProps({
      config: {
        items: [{ actions: '5', subjectId: '42', subjectType: 2 }],
        inherited: [],
        resourceId: '42',
        resourceType: 'document',
        version: 1,
      },
    });
    await flushPromises();
    expect(wrapper.findAll('.rounded-lg')).toHaveLength(1);
    expect(wrapper.vm.getItems()).toEqual([
      { actions: '5', subjectId: '42', subjectType: 2 },
    ]);
  });
});
