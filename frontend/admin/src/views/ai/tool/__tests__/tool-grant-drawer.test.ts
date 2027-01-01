import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ToolGrantDrawer from '../tool-grant-drawer.vue';
import {
  installWindowStubs,
  makeTool,
  messageSpies,
  windowModalConfirm,
} from './tool-test-kit';

const api = vi.hoisted(() => ({
  applyAiToolGrantDeltas: vi.fn(),
  getAiToolList: vi.fn(),
  getAiToolRoleOptions: vi.fn(),
  saveAiToolGrant: vi.fn(),
}));

vi.mock('@/api/ai/tool', () => api);

vi.mock('antdv-next', async () => {
  const { createAntdvStubs } = await import('./tool-test-kit');
  return createAntdvStubs();
});

vi.mock('@antdv-next/icons', async () => {
  const { createIconStubs } = await import('./tool-test-kit');
  return createIconStubs();
});

vi.mock('@mud/ui/icons', async () => {
  const { createIconifyStub } = await import('./tool-test-kit');
  return { IconifyIcon: createIconifyStub() };
});

vi.mock('../role-multi-select.vue', () => ({
  default: defineComponent({
    name: 'ToolRoleMultiSelect',
    props: ['disabled', 'modelValue', 'placeholder'],
    emits: ['update:modelValue'],
    setup(_: unknown, { expose }: any) {
      expose({
        loadMore: vi.fn(),
        nameOf: (id: string) => `角色${id}`,
        reload: vi.fn(),
        rememberGrants: vi.fn(),
      });
      return () => h('div', { class: 'role-multi-select-stub' });
    },
  }),
}));

const grantableTool = makeTool({
  description: '检索文档',
  displayName: '文档检索',
  effectKind: 'read',
  name: 'search_documents',
  roleGrants: [
    { roleId: '5', roleName: '管理员', state: 'enabled' },
    { roleId: '6', roleName: '运营', state: 'enabled' },
    { roleId: '9', roleName: '旧角色', state: 'disabled' },
  ],
  toolKey: 'business:search_documents',
});

const builtinTool = makeTool({
  categoryCode: 'builtin',
  description: '获取当前登录用户',
  displayName: '当前用户信息',
  name: 'get_current_user',
  requiresGrant: false,
  toolKey: 'builtin:get_current_user',
});

function mountDrawer(
  props: Partial<{
    canEdit: boolean;
    initialTab: 'detail' | 'grant';
    open: boolean;
    tool: null | typeof grantableTool;
  }> = {},
) {
  return mount(ToolGrantDrawer, {
    props: {
      canEdit: true,
      initialTab: 'grant',
      open: true,
      tool: grantableTool,
      ...props,
    },
  });
}

function roleSelect(wrapper: any) {
  return wrapper.findComponent({ name: 'ToolRoleMultiSelect' });
}

beforeEach(() => {
  vi.clearAllMocks();
  installWindowStubs();
  api.saveAiToolGrant.mockResolvedValue(undefined);
});

describe('AI 工具授权抽屉', () => {
  it('默认可授权工具停在角色授权页签，展示生效角色且未变更时不可保存', async () => {
    const wrapper = mountDrawer({
      tool: makeTool({
        displayName: '文档检索',
        name: 'search_documents',
        roleGrants: [
          { roleId: '5', roleName: '管理员', state: 'enabled' },
          { roleId: '6', roleName: '运营', state: 'enabled' },
        ],
        toolKey: 'business:search_documents',
      }),
    });
    await flushPromises();

    expect(
      wrapper.findAll('[data-tab]').map((tab) => tab.attributes('data-tab')),
    ).toEqual(['grant', 'detail']);
    expect(wrapper.find('[data-testid="grant-policy"]').exists()).toBe(true);
    expect(roleSelect(wrapper).props('modelValue')).toEqual(['5', '6']);
    expect(roleSelect(wrapper).props('disabled')).toBe(false);
    expect(wrapper.find('[data-testid="invalid-grants"]').exists()).toBe(false);
    expect(wrapper.find('[data-testid="change-summary"]').text()).toContain(
      '授权未发生变化',
    );
    expect(
      wrapper.find('[data-testid="save-grant"]').attributes('disabled'),
    ).toBeDefined();
  });

  it('未授权工具默认仅超级管理员，切换到指定角色后可编辑角色选择', async () => {
    const wrapper = mountDrawer({
      tool: makeTool({
        displayName: '天气查询',
        name: 'weather_query',
        toolKey: 'mcp:1:weather_query',
      }),
    });
    await flushPromises();

    expect(roleSelect(wrapper).props('modelValue')).toEqual([]);
    expect(roleSelect(wrapper).props('disabled')).toBe(true);
    expect(
      wrapper.find('[data-testid="save-grant"]').attributes('disabled'),
    ).toBeDefined();

    wrapper
      .findComponent({ name: 'AntRadioGroup' })
      .vm.$emit('update:value', 'specified');
    await flushPromises();
    expect(roleSelect(wrapper).props('disabled')).toBe(false);
  });

  it('切换为仅超级管理员可用后提示移除数量，保存时清空角色授权', async () => {
    const wrapper = mountDrawer();
    await flushPromises();

    wrapper
      .findComponent({ name: 'AntRadioGroup' })
      .vm.$emit('update:value', 'superAdminOnly');
    await flushPromises();

    expect(wrapper.find('[data-testid="policy-super-warning"]').text()).toBe(
      '保存后将移除现有 2 个角色的授权',
    );
    const removed = wrapper.find('[data-testid="summary-removed"]');
    expect(removed.text()).toContain('移除 2 个角色');
    expect(removed.text()).toContain('管理员');
    expect(removed.text()).toContain('运营');

    const saveButton = wrapper.find('[data-testid="save-grant"]');
    expect(saveButton.attributes('disabled')).toBeUndefined();
    await saveButton.trigger('click');
    await flushPromises();

    expect(api.saveAiToolGrant).toHaveBeenCalledWith({
      roleIds: [],
      toolKey: 'business:search_documents',
    });
    expect(messageSpies.success).toHaveBeenCalledWith('授权已保存');
    expect(wrapper.emitted('saved')).toHaveLength(1);
    expect(wrapper.emitted('update:open')).toEqual([[false]]);
  });

  it('新增角色后保存生效角色集合，且仅在存在失效授权时也可直接清理', async () => {
    const wrapper = mountDrawer();
    await flushPromises();

    roleSelect(wrapper).vm.$emit('update:modelValue', ['5', '6', '7']);
    await flushPromises();
    expect(wrapper.find('[data-testid="summary-added"]').text()).toContain(
      '新增 1 个角色',
    );
    await wrapper.find('[data-testid="save-grant"]').trigger('click');
    await flushPromises();
    expect(api.saveAiToolGrant).toHaveBeenCalledWith({
      roleIds: ['5', '6', '7'],
      toolKey: 'business:search_documents',
    });

    api.saveAiToolGrant.mockClear();
    const cleanupOnly = mountDrawer({
      tool: makeTool({
        displayName: '清理工具',
        name: 'cleanup_tool',
        roleGrants: [
          { roleId: '5', roleName: '管理员', state: 'enabled' },
          { roleId: '9', roleName: '旧角色', state: 'disabled' },
        ],
        toolKey: 'business:cleanup_tool',
      }),
    });
    await flushPromises();
    const invalidBlock = cleanupOnly.find('[data-testid="invalid-grants"]');
    expect(invalidBlock.text()).toContain('旧角色');
    expect(invalidBlock.text()).toContain('已停用');
    expect(cleanupOnly.find('[data-testid="change-summary"]').text()).toContain(
      '保存后，1 个已停用或已删除角色的残留授权将被一并清理',
    );
    const saveButton = cleanupOnly.find('[data-testid="save-grant"]');
    expect(saveButton.attributes('disabled')).toBeUndefined();
    await saveButton.trigger('click');
    await flushPromises();
    expect(api.saveAiToolGrant).toHaveBeenCalledWith({
      roleIds: ['5'],
      toolKey: 'business:cleanup_tool',
    });
  });

  it('只读用户仅展示当前策略与禁用态角色选择，不渲染保存按钮', async () => {
    const wrapper = mountDrawer({ canEdit: false });
    await flushPromises();

    expect(wrapper.find('[data-testid="grant-policy"]').exists()).toBe(false);
    expect(roleSelect(wrapper).props('disabled')).toBe(true);
    expect(wrapper.find('[data-testid="save-grant"]').exists()).toBe(false);
    expect(wrapper.text()).toContain('当前账号仅可查看授权，没有修改权限');
  });

  it('内置工具只展示工具详情页签并可跳转智能体或 MCP 服务治理页', async () => {
    const wrapper = mountDrawer({ tool: builtinTool });
    await flushPromises();

    expect(
      wrapper.findAll('[data-tab]').map((tab) => tab.attributes('data-tab')),
    ).toEqual(['detail']);
    expect(wrapper.findComponent({ name: 'ToolDetailPanel' }).exists()).toBe(
      true,
    );

    wrapper
      .findComponent({ name: 'ToolDetailPanel' })
      .vm.$emit('navigate', 'mcp');
    expect(wrapper.emitted('navigate')).toEqual([['mcp']]);
  });

  it('存在未保存修改时关闭抽屉需确认，确认后关闭', async () => {
    const wrapper = mountDrawer();
    await flushPromises();

    roleSelect(wrapper).vm.$emit('update:modelValue', ['5', '6', '7']);
    await flushPromises();
    wrapper.findComponent({ name: 'AntDrawer' }).vm.$emit('close');
    await flushPromises();
    expect(windowModalConfirm).toHaveBeenCalledTimes(1);
    expect(wrapper.emitted('update:open')).toBeUndefined();

    const options = windowModalConfirm.mock.calls[0]?.[0];
    options.onOk();
    await flushPromises();
    expect(wrapper.emitted('update:open')).toEqual([[false]]);

    const clean = mountDrawer();
    await flushPromises();
    clean.findComponent({ name: 'AntDrawer' }).vm.$emit('close');
    await flushPromises();
    expect(windowModalConfirm).toHaveBeenCalledTimes(1);
    expect(clean.emitted('update:open')).toEqual([[false]]);
  });

  it('保存失败时提示错误且保持抽屉打开', async () => {
    api.saveAiToolGrant.mockRejectedValueOnce(new Error('授权写入失败'));
    const wrapper = mountDrawer();
    await flushPromises();

    roleSelect(wrapper).vm.$emit('update:modelValue', ['5', '6', '7']);
    await flushPromises();
    await wrapper.find('[data-testid="save-grant"]').trigger('click');
    await flushPromises();

    expect(messageSpies.error).toHaveBeenCalledWith('授权写入失败');
    expect(wrapper.emitted('saved')).toBeUndefined();
    expect(wrapper.emitted('update:open')).toBeUndefined();
  });
});
