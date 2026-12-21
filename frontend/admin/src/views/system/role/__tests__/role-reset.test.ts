import { flushPromises, mount } from '@vue/test-utils';
import { h, ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { emitter } from '../mitt';
import RoleSearchFormStub from '../role-search.vue';
import RolePage from '../role.vue';

const api = vi.hoisted(() => ({
  roleChangeStatus: vi.fn(async () => ({})),
  roleExport: vi.fn(),
  roleExportPdf: vi.fn(),
  roleList: vi.fn(),
  roleRemove: vi.fn(async () => ({})),
}));

vi.mock('@/api/system/role', () => api);

vi.mock('@/components', async () => {
  const { createVbenModalStub } =
    await import('../../../document/__tests__/vben-modal-stub');
  return { useVbenModal: createVbenModalStub([]) };
});

vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));

vi.mock('@/components/global', async () => {
  const { defineComponent } = await import('vue');
  return {
    ApiSwitch: defineComponent({
      name: 'ApiSwitchStub',
      setup: () => () => null,
    }),
  };
});

vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: async (_ref: unknown, values: unknown) =>
    values ?? {},
  useTableQuery: () => ({ query: vi.fn(), reload: vi.fn() }),
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('@/locales', () => ({ $t: (key: string) => key }));

vi.mock('@/utils/file/export', () => ({
  useBlobExport: () => ({
    buildExportFileName: () => 'export.xlsx',
    exportBlob: vi.fn(),
    exportLoading: ref(false),
  }),
}));

vi.mock('@antdv-next/icons', async () => {
  const { defineComponent } = await import('vue');
  const Icon = defineComponent({ setup: () => () => null });
  return {
    DeleteOutlined: Icon,
    DownloadOutlined: Icon,
    MoreOutlined: Icon,
    PlusOutlined: Icon,
    UsergroupAddOutlined: Icon,
  };
});

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('antdv-next', async () => {
  const { defineComponent, h: render } = await import('vue');
  const slotComponent = (name: string) =>
    defineComponent({
      name,
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', { class: name }, slots.default?.()),
    });
  return {
    Dropdown: slotComponent('DropdownStub'),
    Popconfirm: slotComponent('PopconfirmStub'),
    Space: slotComponent('SpaceStub'),
    Spin: slotComponent('SpinStub'),
    Tag: slotComponent('TagStub'),
  };
});

vi.mock('vxe-table', async () => {
  const { VxeGridStub } =
    await import('../../../document/__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});

vi.mock('../role-search.vue', async () => {
  const { defineComponent, h: render } = await import('vue');
  return {
    default: defineComponent({
      name: 'RoleSearchFormStub',
      emits: ['reset', 'submit'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', { class: 'role-search' }, slots.toolbar?.()),
    }),
  };
});

vi.mock('../role-modal.vue', async () => {
  const { defineComponent } = await import('vue');
  return { default: defineComponent({ setup: () => () => null }) };
});

vi.mock('../role-auth-modal.vue', async () => {
  const { defineComponent } = await import('vue');
  return { default: defineComponent({ setup: () => () => null }) };
});

const ActionButtonStub = {
  setup:
    (_: unknown, { slots }: any) =>
    () =>
      h('button', slots.default?.()),
};

async function mountPage() {
  const wrapper = mount(RolePage, {
    global: {
      components: { ActionButton: ActionButtonStub, AButton: ActionButtonStub },
      directives: { access: { mounted: () => undefined } },
    },
  });
  await flushPromises();
  return wrapper;
}

describe('role page', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    api.roleList.mockResolvedValue({
      rows: [
        { roleId: 1, roleKey: 'common', roleName: '普通角色', status: '0' },
      ],
      total: 1,
    });
  });

  it('重置后清空联动并通知右栏，再点同一行仍会推送', async () => {
    const emitSpy = vi.spyOn(emitter, 'emit');
    const wrapper = await mountPage();

    const row = wrapper.find('.row');
    expect(row.exists()).toBe(true);

    await row.trigger('click');
    expect(
      emitSpy.mock.calls.filter(([event]) => event === 'rowClick'),
    ).toHaveLength(1);

    // 同一行再次点击：不重复推送（right panel 已加载）
    await row.trigger('click');
    expect(
      emitSpy.mock.calls.filter(([event]) => event === 'rowClick'),
    ).toHaveLength(1);

    wrapper.findComponent(RoleSearchFormStub as any).vm.$emit('reset');
    await flushPromises();
    expect(
      emitSpy.mock.calls.filter(([event]) => event === 'reset'),
    ).toHaveLength(1);

    // 重置后 lastRoleId 必须清空，否则再点同一行不会刷新右栏
    await row.trigger('click');
    expect(
      emitSpy.mock.calls.filter(([event]) => event === 'rowClick'),
    ).toHaveLength(2);

    wrapper.unmount();
  });
});
