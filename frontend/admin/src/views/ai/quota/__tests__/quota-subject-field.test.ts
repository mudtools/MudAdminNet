/* eslint-disable vue/one-component-per-file -- 用例使用多个轻量桩组件 */
import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import QuotaSubjectField from '../quota-subject-field.vue';

const roleApi = vi.hoisted(() => ({ roleOptionSelect: vi.fn() }));
vi.mock('@/api/system/role', () => roleApi);

const userApi = vi.hoisted(() => ({ getDeptTree: vi.fn() }));
vi.mock('@/api/system/user', () => userApi);

vi.mock('@/components', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    DeptTreeSelect: defineComponent({
      name: 'DeptTreeSelect',
      props: {
        api: { default: undefined, type: Function },
        multiple: { default: false, type: Boolean },
        placeholder: { default: '', type: String },
        value: { default: undefined, type: String },
        values: { default: () => [], type: Array },
      },
      emits: ['update:value', 'update:values'],
      setup(props: any) {
        return () =>
          h('div', {
            class: props.multiple ? 'dept-tree-multiple' : 'dept-tree-single',
          });
      },
    }),
  };
});

vi.mock('@/components/selectors', () => ({
  createUserSelectorSource: () => ({}),
  userSelectorColumns: () => [],
  userSelectorLabels: () => ({
    keywordPlaceholder: 'keyword',
    multiTitle: 'multi',
    title: 'title',
  }),
  userStatusOptions: () => [
    { label: '正常', value: '0' },
    { label: '停用', value: '1' },
  ],
}));

vi.mock('@/utils', () => ({ getPopupContainer: () => document.body }));

vi.mock('@mud/ui/business/selector', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    SelectorField: defineComponent({
      name: 'SelectorField',
      props: {
        mode: { default: 'single', type: String },
        modelValue: { default: undefined, type: [String, Array] },
      },
      emits: ['update:modelValue'],
      setup(props: any) {
        return () => h('div', { class: `user-selector-${props.mode}` });
      },
    }),
  };
});

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({
    t: (key: string) => key,
  }),
}));

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Select: defineComponent({
      name: 'MockSelect',
      props: {
        mode: { default: undefined, type: String },
        options: { default: () => [], type: Array },
        value: { default: undefined, type: [String, Array] },
      },
      emits: ['update:value'],
      setup(props: any) {
        return () =>
          h('div', {
            class:
              props.mode === 'multiple'
                ? 'role-select-multiple'
                : 'role-select-single',
            'data-option-count': String((props.options ?? []).length),
          });
      },
    }),
  };
});

beforeEach(() => {
  vi.clearAllMocks();
  roleApi.roleOptionSelect.mockResolvedValue([
    { roleId: 3, roleName: '试用期' },
  ]);
  userApi.getDeptTree.mockResolvedValue([]);
});

describe('额度主体选择器', () => {
  it('用户主体渲染用户选择器，批量时切换为多选', () => {
    const single = mount(QuotaSubjectField, {
      props: { subjectType: 'User' },
    });
    expect(single.find('.user-selector-single').exists()).toBe(true);

    const multiple = mount(QuotaSubjectField, {
      props: { multiple: true, subjectType: 'User' },
    });
    expect(multiple.find('.user-selector-multiple').exists()).toBe(true);
  });

  it('部门主体渲染部门树，批量时使用多选绑定', () => {
    const single = mount(QuotaSubjectField, {
      props: { subjectType: 'Dept' },
    });
    expect(single.find('.dept-tree-single').exists()).toBe(true);

    const multiple = mount(QuotaSubjectField, {
      props: { multiple: true, subjectType: 'Dept' },
    });
    expect(multiple.find('.dept-tree-multiple').exists()).toBe(true);
  });

  it('角色主体加载角色下拉并按批量模式切换多选', async () => {
    const wrapper = mount(QuotaSubjectField, {
      props: { subjectType: 'Role' },
    });
    await flushPromises();

    const select = wrapper.find('.role-select-single');
    expect(select.exists()).toBe(true);
    expect(select.attributes('data-option-count')).toBe('1');

    const multiple = mount(QuotaSubjectField, {
      props: { multiple: true, subjectType: 'Role' },
    });
    await flushPromises();
    expect(multiple.find('.role-select-multiple').exists()).toBe(true);
  });

  it('全局默认不渲染任何主体控件', () => {
    const wrapper = mount(QuotaSubjectField, {
      props: { subjectType: 'Global' },
    });
    expect(wrapper.find('.user-selector-single').exists()).toBe(false);
    expect(wrapper.find('.dept-tree-single').exists()).toBe(false);
    expect(wrapper.find('.role-select-single').exists()).toBe(false);
  });
});
