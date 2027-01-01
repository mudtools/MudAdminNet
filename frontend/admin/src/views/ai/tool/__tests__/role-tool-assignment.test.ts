import type { AiToolItem } from '@/api/ai/tool/model';

import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import RoleToolAssignment from '../role-tool-assignment.vue';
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

const roles = [
  { code: 'admin', id: '5', name: '管理员' },
  { code: 'ops', id: '6', name: '运营' },
];

const tools: AiToolItem[] = [
  makeTool({
    categoryCode: 'builtin',
    displayName: '当前用户信息',
    name: 'get_current_user',
    requiresGrant: false,
    toolKey: 'builtin:get_current_user',
  }),
  makeTool({
    displayName: '文档检索',
    effectKind: 'read',
    name: 'search_docs',
    roleGrants: [{ roleId: '5', roleName: '管理员', state: 'enabled' }],
    toolKey: 'business:search_docs',
  }),
  makeTool({
    displayName: '工单查询',
    name: 'list_tickets',
    roleGrants: [{ roleId: '6', roleName: '运营', state: 'enabled' }],
    toolKey: 'business:list_tickets',
  }),
  makeTool({
    categoryCode: 'mcp',
    displayName: '天气查询',
    effectKind: 'network',
    groupName: '天气服务',
    name: 'weather_query',
    toolKey: 'mcp:1:weather_query',
  }),
];

function mountAssignment(canEdit = true) {
  return mount(RoleToolAssignment, { props: { canEdit, tools } });
}

async function selectRole(wrapper: any, roleId: string) {
  await wrapper.find(`[data-role-id="${roleId}"]`).trigger('click');
  await flushPromises();
}

beforeEach(() => {
  vi.clearAllMocks();
  installWindowStubs();
  api.getAiToolRoleOptions.mockResolvedValue({ rows: roles, total: 2 });
  api.applyAiToolGrantDeltas.mockResolvedValue({
    addedCount: 1,
    changedToolCount: 1,
    removedCount: 0,
  });
});

describe('按角色批量配置工具授权', () => {
  it('加载角色目录并展示每个角色已生效的工具数量', async () => {
    const wrapper = mountAssignment();
    await flushPromises();

    expect(api.getAiToolRoleOptions).toHaveBeenCalledWith({
      keyword: undefined,
      pageNum: 1,
      pageSize: 20,
    });
    const admin = wrapper.find('[data-role-id="5"]');
    expect(admin.text()).toContain('管理员');
    expect(admin.text()).toContain('1 项');
    expect(wrapper.text()).toContain('请选择左侧角色以配置工具授权');
  });

  it('选择角色后按来源与分组列出可授权工具，并提示内置工具免授权', async () => {
    const wrapper = mountAssignment();
    await flushPromises();
    await selectRole(wrapper, '5');

    expect(wrapper.text()).toContain('当前角色：管理员（admin）');
    expect(wrapper.find('[data-testid="role-selection-summary"]').text()).toBe(
      '已选 1 项（较初始 +0 / -0）',
    );
    const groups = wrapper.findAll('[data-group]');
    expect(groups.map((group) => group.attributes('data-group'))).toEqual([
      'business::',
      'mcp::天气服务',
    ]);
    expect(groups[0]?.text()).toContain('业务');
    expect(groups[0]?.text()).toContain('已选 1 / 共 2');
    expect(groups[0]?.text()).toContain('文档检索');
    expect(groups[0]?.text()).toContain('search_docs');
    expect(groups[1]?.text()).toContain('MCP · 天气服务');
    expect(groups[1]?.text()).toContain('天气查询');
    expect(wrapper.text()).not.toContain('当前用户信息');
    expect(wrapper.text()).toContain(
      '另有 1 个内置工具默认对所有登录用户免角色授权',
    );
  });

  it('支持关键词、来源与已选状态过滤工具', async () => {
    const wrapper = mountAssignment();
    await flushPromises();
    await selectRole(wrapper, '5');

    const keyword = wrapper.find('[data-testid="role-tool-keyword"]');
    await keyword.setValue('天气');
    await flushPromises();
    expect(
      wrapper
        .findAll('[data-group]')
        .map((group) => group.attributes('data-group')),
    ).toEqual(['mcp::天气服务']);

    await keyword.setValue('不存在');
    await flushPromises();
    expect(wrapper.text()).toContain('没有匹配的工具');

    await keyword.setValue('');
    await wrapper
      .find('[data-testid="role-source-filter"]')
      .setValue('business');
    await flushPromises();
    expect(
      wrapper
        .findAll('[data-group]')
        .map((group) => group.attributes('data-group')),
    ).toEqual(['business::']);

    await wrapper.find('[data-testid="role-source-filter"]').setValue('all');
    await wrapper
      .find('[data-testid="role-visibility-filter"]')
      .setValue('granted');
    await flushPromises();
    expect(
      wrapper
        .findAll('[data-tool-key]')
        .map((item) => item.attributes('data-tool-key')),
    ).toEqual(['business:search_docs']);

    await wrapper
      .find('[data-testid="role-visibility-filter"]')
      .setValue('ungranted');
    await flushPromises();
    expect(
      wrapper
        .findAll('[data-tool-key]')
        .map((item) => item.attributes('data-tool-key')),
    ).toEqual(['business:list_tickets', 'mcp:1:weather_query']);

    await wrapper
      .find('[data-testid="role-visibility-filter"]')
      .setValue('all');
    await flushPromises();
    expect(wrapper.findAll('[data-tool-key]')).toHaveLength(3);
  });

  it('角色搜索按输入关键字重新请求（防抖后）', async () => {
    const wrapper = mountAssignment();
    await flushPromises();

    await wrapper.find('[data-testid="role-keyword"]').setValue('运');
    await new Promise((resolve) => setTimeout(resolve, 300));
    await flushPromises();

    expect(api.getAiToolRoleOptions).toHaveBeenLastCalledWith({
      keyword: '运',
      pageNum: 1,
      pageSize: 20,
    });
  });

  it('勾选工具后汇总差量，保存时只提交该角色的新增与移除差集', async () => {
    const wrapper = mountAssignment();
    await flushPromises();
    await selectRole(wrapper, '5');

    await wrapper
      .find('[data-tool-key="business:list_tickets"] input[type="checkbox"]')
      .setValue(true);
    await flushPromises();

    expect(wrapper.emitted('dirty')).toEqual([[true]]);
    expect(wrapper.find('[data-testid="role-selection-summary"]').text()).toBe(
      '已选 2 项（较初始 +1 / -0）',
    );
    const saveButton = wrapper.find('[data-testid="save-role-changes"]');
    expect(saveButton.attributes('disabled')).toBeUndefined();
    await saveButton.trigger('click');
    await flushPromises();

    expect(windowModalConfirm).toHaveBeenCalledTimes(1);
    const confirmOptions = windowModalConfirm.mock.calls[0]?.[0];
    expect(confirmOptions.content).toContain('「管理员」');
    expect(confirmOptions.content).toContain('新增 1 个工具权限');
    expect(confirmOptions.content).toContain('移除 0 个工具权限');
    expect(api.applyAiToolGrantDeltas).not.toHaveBeenCalled();

    confirmOptions.onOk();
    await flushPromises();

    expect(api.applyAiToolGrantDeltas).toHaveBeenCalledWith([
      { addRoleIds: ['5'], toolKey: 'business:list_tickets' },
    ]);
    expect(messageSpies.success).toHaveBeenCalledWith(
      '保存成功：新增授权 1 项，移除授权 0 项',
    );
    expect(wrapper.emitted('saved')?.[0]).toEqual([
      { addedCount: 1, changedToolCount: 1, removedCount: 0 },
    ]);
    expect(wrapper.find('[data-testid="role-selection-summary"]').text()).toBe(
      '已选 2 项（较初始 +0 / -0）',
    );
    expect(
      (
        wrapper.find(
          '[data-tool-key="business:list_tickets"] input[type="checkbox"]',
        ).element as HTMLInputElement
      ).checked,
    ).toBe(true);
  });

  it('取消勾选已授权工具产生移除差量，放弃更改恢复初始勾选', async () => {
    const wrapper = mountAssignment();
    await flushPromises();
    await selectRole(wrapper, '5');

    const checkbox = wrapper.find(
      '[data-tool-key="business:search_docs"] input[type="checkbox"]',
    );
    await checkbox.setValue(false);
    await flushPromises();
    expect(wrapper.find('[data-testid="role-selection-summary"]').text()).toBe(
      '已选 0 项（较初始 +0 / -1）',
    );

    await wrapper.find('[data-testid="discard-role-changes"]').trigger('click');
    await flushPromises();
    expect(wrapper.find('[data-testid="role-selection-summary"]').text()).toBe(
      '已选 1 项（较初始 +0 / -0）',
    );
    expect(
      (
        wrapper.find(
          '[data-tool-key="business:search_docs"] input[type="checkbox"]',
        ).element as HTMLInputElement
      ).checked,
    ).toBe(true);
    expect(wrapper.emitted('dirty')?.at(-1)).toEqual([false]);
  });

  it('分组全选与取消整组切换组内工具勾选状态', async () => {
    const wrapper = mountAssignment();
    await flushPromises();
    await selectRole(wrapper, '5');

    const group = wrapper.find('[data-group="business::"]');
    const toggle = group
      .findAll('button')
      .find((button) => button.text().includes('全选本组'));
    await toggle?.trigger('click');
    await flushPromises();
    expect(wrapper.find('[data-testid="role-selection-summary"]').text()).toBe(
      '已选 2 项（较初始 +1 / -0）',
    );
    expect(
      wrapper.find('[data-group="business::"]').text().includes('取消本组'),
    ).toBe(true);

    const clear = wrapper
      .find('[data-group="business::"]')
      .findAll('button')
      .find((button) => button.text().includes('取消本组'));
    await clear?.trigger('click');
    await flushPromises();
    expect(wrapper.find('[data-testid="role-selection-summary"]').text()).toBe(
      '已选 0 项（较初始 +0 / -1）',
    );
  });

  it('启用筛选后组全选仅作用于可见工具并在按钮文案标明范围', async () => {
    const wrapper = mountAssignment();
    await flushPromises();
    await selectRole(wrapper, '5');

    await wrapper.find('[data-testid="role-tool-keyword"]').setValue('工单');
    await flushPromises();
    const group = wrapper.find('[data-group="business::"]');
    expect(group.text()).toContain('全选可见（1）');
    const toggle = group
      .findAll('button')
      .find((button) => button.text().includes('全选可见'));
    await toggle?.trigger('click');
    await flushPromises();

    expect(wrapper.find('[data-testid="role-selection-summary"]').text()).toBe(
      '已选 2 项（较初始 +1 / -0）',
    );
    expect(wrapper.findAll('[data-tool-key]')).toHaveLength(1);
    expect(wrapper.find('[data-group="business::"]').text()).toContain(
      '取消可见（1）',
    );
  });

  it('保存中锁定勾选与角色切换，避免并发修改污染差集', async () => {
    api.applyAiToolGrantDeltas.mockReturnValueOnce(new Promise(() => {}));
    const wrapper = mountAssignment();
    await flushPromises();
    await selectRole(wrapper, '5');

    await wrapper
      .find('[data-tool-key="business:list_tickets"] input[type="checkbox"]')
      .setValue(true);
    await flushPromises();
    await wrapper.find('[data-testid="save-role-changes"]').trigger('click');
    await flushPromises();
    windowModalConfirm.mock.calls.at(-1)?.[0].onOk();
    await flushPromises();

    expect(wrapper.emitted('busy')).toEqual([[true]]);
    const checkbox = wrapper.find(
      '[data-tool-key="business:search_docs"] input[type="checkbox"]',
    );
    expect(checkbox.attributes('disabled')).toBeDefined();
    await wrapper.find('[data-role-id="6"]').trigger('click');
    await flushPromises();
    expect(wrapper.text()).toContain('当前角色：管理员（admin）');
    expect(wrapper.find('[data-testid="role-selection-summary"]').text()).toBe(
      '已选 2 项（较初始 +1 / -0）',
    );
  });

  it('存在未保存更改时切换角色需确认，确认后加载新角色初始勾选', async () => {
    const wrapper = mountAssignment();
    await flushPromises();
    await selectRole(wrapper, '5');

    await wrapper
      .find('[data-tool-key="business:list_tickets"] input[type="checkbox"]')
      .setValue(true);
    await flushPromises();
    await wrapper.find('[data-role-id="6"]').trigger('click');
    await flushPromises();

    expect(windowModalConfirm).toHaveBeenCalledTimes(1);
    expect(wrapper.text()).toContain('当前角色：管理员（admin）');

    windowModalConfirm.mock.calls[0]?.[0].onOk();
    await flushPromises();
    expect(wrapper.text()).toContain('当前角色：运营（ops）');
    expect(wrapper.find('[data-testid="role-selection-summary"]').text()).toBe(
      '已选 1 项（较初始 +0 / -0）',
    );
    expect(
      (
        wrapper.find(
          '[data-tool-key="business:list_tickets"] input[type="checkbox"]',
        ).element as HTMLInputElement
      ).checked,
    ).toBe(true);
    expect(
      (
        wrapper.find(
          '[data-tool-key="business:search_docs"] input[type="checkbox"]',
        ).element as HTMLInputElement
      ).checked,
    ).toBe(false);

    await wrapper.find('[data-role-id="5"]').trigger('click');
    await flushPromises();
    expect(windowModalConfirm).toHaveBeenCalledTimes(1);
    expect(wrapper.text()).toContain('当前角色：管理员（admin）');
  });

  it('只读用户不能修改勾选或不显示保存按钮', async () => {
    const wrapper = mountAssignment(false);
    await flushPromises();
    await selectRole(wrapper, '5');

    expect(wrapper.find('[data-testid="save-role-changes"]').exists()).toBe(
      false,
    );
    const checkbox = wrapper.find(
      '[data-tool-key="business:search_docs"] input[type="checkbox"]',
    );
    expect(checkbox.attributes('disabled')).toBeDefined();
    expect(
      wrapper.find('[data-testid="role-selection-summary"]').text(),
    ).toContain('+0 / -0');
  });

  it('保存失败时提示错误并保留未保存更改', async () => {
    api.applyAiToolGrantDeltas.mockRejectedValueOnce(new Error('写入失败'));
    const wrapper = mountAssignment();
    await flushPromises();
    await selectRole(wrapper, '5');

    await wrapper
      .find('[data-tool-key="business:list_tickets"] input[type="checkbox"]')
      .setValue(true);
    await flushPromises();
    await wrapper.find('[data-testid="save-role-changes"]').trigger('click');
    await flushPromises();
    windowModalConfirm.mock.calls[0]?.[0].onOk();
    await flushPromises();

    expect(messageSpies.error).toHaveBeenCalledWith('写入失败');
    expect(wrapper.emitted('saved')).toBeUndefined();
    expect(wrapper.find('[data-testid="role-selection-summary"]').text()).toBe(
      '已选 2 项（较初始 +1 / -0）',
    );
  });
});
