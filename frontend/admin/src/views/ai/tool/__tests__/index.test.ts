import type { AiToolItem } from '@/api/ai/tool/model';

import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ToolPage from '../index.vue';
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

const access = vi.hoisted(() => ({ canEdit: true }));
const route = vi.hoisted(() => ({
  path: '/ai/tool',
  query: {} as Record<string, unknown>,
}));
const router = vi.hoisted(() => ({ push: vi.fn(), replace: vi.fn() }));

vi.mock('@/api/ai/tool', () => api);

vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => access.canEdit }),
}));

vi.mock('vue-router', () => ({
  useRoute: () => route,
  useRouter: () => router,
}));

vi.mock('@/components', async () => {
  const { defineComponent: define, h: render } = await import('vue');
  return {
    Page: define({
      name: 'PageStub',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('main', [slots.default?.(), slots.extra?.()]),
    }),
  };
});

vi.mock('@/components/vxe-table', () => ({
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('vxe-table', async () => {
  const { VxeGridStub } =
    await import('../../../document/__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});

vi.mock('@antdv-next/icons', async () => {
  const { createIconStubs } = await import('./tool-test-kit');
  return createIconStubs();
});

vi.mock('@mud/ui/icons', async () => {
  const { createIconifyStub } = await import('./tool-test-kit');
  return { IconifyIcon: createIconifyStub() };
});

vi.mock('antdv-next', async () => {
  const { createAntdvStubs } = await import('./tool-test-kit');
  return createAntdvStubs();
});

vi.mock('../tool-grant-drawer.vue', () => ({
  default: defineComponent({
    name: 'ToolGrantDrawer',
    props: ['canEdit', 'initialTab', 'open', 'tool'],
    emits: ['navigate', 'saved', 'update:open'],
    setup: () => () => h('div', { class: 'grant-drawer-stub' }),
  }),
}));

vi.mock('../tool-batch-grant-modal.vue', () => ({
  default: defineComponent({
    name: 'ToolBatchGrantModal',
    props: ['action', 'open', 'toolKeys'],
    emits: ['submitted', 'update:open'],
    setup: () => () => h('div', { class: 'batch-modal-stub' }),
  }),
}));

vi.mock('../role-tool-assignment.vue', () => ({
  default: defineComponent({
    name: 'RoleToolAssignment',
    props: ['canEdit', 'tools'],
    emits: ['busy', 'dirty', 'saved'],
    setup: () => () => h('div', { class: 'role-assignment-stub' }),
  }),
}));

const builtinTool = makeTool({
  categoryCode: 'builtin',
  description: '获取当前登录用户',
  displayName: '当前用户信息',
  name: 'get_current_user',
  requiresGrant: false,
  toolKey: 'builtin:get_current_user',
});
const searchTool = makeTool({
  description: '检索文档',
  displayName: '文档检索',
  effectKind: 'read',
  name: 'search_documents',
  roleGrants: [{ roleId: '2', roleName: '运营角色', state: 'enabled' }],
  toolKey: 'business:search_documents',
});
const legacyTool = makeTool({
  displayName: '历史工具',
  name: 'legacy_tool',
  roleGrants: [{ roleId: '9', roleName: '已停用角色', state: 'disabled' }],
  toolKey: 'business:legacy_tool',
});
const weatherTool = makeTool({
  categoryCode: 'mcp',
  displayName: 'weather_query',
  effectKind: 'network',
  groupName: '天气服务',
  name: 'weather_query',
  toolKey: 'mcp:1:weather_query',
});

const fixtureTools: AiToolItem[] = [
  builtinTool,
  searchTool,
  legacyTool,
  weatherTool,
];

function toolCards(wrapper: any) {
  return wrapper.findAllComponents({ name: 'AiToolCard' });
}

function cardByKey(wrapper: any, toolKey: string) {
  return toolCards(wrapper).find(
    (card: any) => card.props('record').toolKey === toolKey,
  );
}

function mountPage() {
  return mount(ToolPage, {
    global: {
      stubs: { 'action-button': { template: '<button><slot /></button>' } },
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  localStorage.clear();
  access.canEdit = true;
  route.path = '/ai/tool';
  route.query = {};
  installWindowStubs();
  api.getAiToolList.mockResolvedValue({ items: fixtureTools });
});

describe('AI 工具授权页', () => {
  it('默认卡片视图按来源分组展示工具卡片与授权状态', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(api.getAiToolList).toHaveBeenCalledTimes(1);
    const cards = toolCards(wrapper);
    expect(cards).toHaveLength(4);

    const groupHeaders = wrapper.findAll('[data-group-header]');
    expect(
      groupHeaders.map((header) => header.attributes('data-group-header')),
    ).toEqual(['builtin', 'business', 'mcp']);
    expect(groupHeaders.map((header) => header.text())).toEqual([
      '内置(1)',
      '业务(2)',
      'MCP(1)',
    ]);

    const builtinCard = cardByKey(wrapper, 'builtin:get_current_user');
    expect(builtinCard.text()).toContain('当前用户信息');
    expect(builtinCard.text()).toContain('get_current_user');
    expect(builtinCard.text()).toContain('登录用户免角色授权');
    expect(builtinCard.find('[data-status]').attributes('data-status')).toBe(
      'grantFree',
    );

    const searchCard = cardByKey(wrapper, 'business:search_documents');
    expect(searchCard.text()).toContain('文档检索');
    expect(searchCard.text()).toContain('检索文档');
    expect(searchCard.text()).toContain('运营角色');
    expect(searchCard.find('[data-status]').attributes('data-status')).toBe(
      'granted',
    );
    expect(searchCard.text()).toContain('配置授权');

    const legacyCard = cardByKey(wrapper, 'business:legacy_tool');
    expect(legacyCard.find('[data-status]').attributes('data-status')).toBe(
      'superAdminOnly',
    );
    expect(legacyCard.text()).toContain('清理失效');
    expect(legacyCard.text()).toContain('去授权');

    const summary = wrapper.find('[data-testid="tool-result-summary"]');
    expect(summary.text()).toBe('共 4 项 · 仅超管可用 2 项');
  });

  it('只读用户隐藏授权动作、行勾选与批量入口', async () => {
    access.canEdit = false;
    const wrapper = mountPage();
    await flushPromises();

    for (const card of toolCards(wrapper)) {
      expect(card.find('input[type="checkbox"]').exists()).toBe(false);
    }
    expect(wrapper.text()).not.toContain('配置授权');
    expect(wrapper.text()).not.toContain('去授权');
    expect(wrapper.find('[data-testid="batch-bar"]').exists()).toBe(false);
    expect(wrapper.findAll('input[type="checkbox"]').length).toBe(0);
  });

  it('按关键词、来源与授权状态筛选，清空后恢复全量', async () => {
    const wrapper = mountPage();
    await flushPromises();
    const filterBar = wrapper.findComponent({ name: 'ToolFilterBar' });

    filterBar.vm.$emit('update:filters', {
      category: 'all',
      effect: 'all',
      grantState: 'all',
      keyword: '文档',
      sort: 'default',
    });
    await flushPromises();
    expect(
      toolCards(wrapper).map((card: any) => card.props('record').name),
    ).toEqual(['search_documents']);

    filterBar.vm.$emit('update:filters', {
      category: 'all',
      effect: 'all',
      grantState: 'all',
      keyword: '',
      sort: 'default',
    });
    await flushPromises();
    await wrapper.find('[data-category="mcp"]').trigger('click');
    await flushPromises();
    expect(
      toolCards(wrapper).map((card: any) => card.props('record').name),
    ).toEqual(['weather_query']);
    expect(
      wrapper.findAll('[data-group-header]').map((header) => header.text()),
    ).toEqual(['天气服务(1)']);

    await wrapper.find('[data-testid="clear-filters"]').trigger('click');
    await flushPromises();
    expect(toolCards(wrapper)).toHaveLength(4);
    expect(wrapper.find('[data-testid="filter-summary"]').exists()).toBe(false);
  });

  it('切换到表格视图后按列渲染工具并展示授权角色', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('[data-option="table"]').trigger('click');
    await flushPromises();

    expect(toolCards(wrapper)).toHaveLength(0);
    const rows = wrapper.findAll('.row');
    expect(rows).toHaveLength(4);
    expect(rows[0]?.text()).toContain('当前用户信息');
    expect(rows[0]?.text()).toContain('get_current_user');
    expect(rows[0]?.text()).toContain('免角色授权');
    expect(rows[1]?.text()).toContain('文档检索');
    expect(rows[1]?.text()).toContain('运营角色');
    expect(rows[2]?.text()).toContain('失效 1');
    expect(rows[3]?.text()).toContain('weather_query');
    expect(localStorage.getItem('mud:view-mode:ai-tool')).toBe('table');
  });

  it('点击卡片动作打开授权抽屉，点击标题打开详情抽屉并可跳转治理页', async () => {
    const wrapper = mountPage();
    await flushPromises();
    const drawer = wrapper.findComponent({ name: 'ToolGrantDrawer' });
    const searchCard = cardByKey(wrapper, 'business:search_documents');

    searchCard
      .findAll('button')
      .find((button: any) => button.text().includes('配置授权'))
      ?.trigger('click');
    await flushPromises();
    expect(drawer.props('open')).toBe(true);
    expect(drawer.props('initialTab')).toBe('grant');
    expect(drawer.props('tool')).toMatchObject({
      toolKey: 'business:search_documents',
    });

    await searchCard.find('[data-card-title]').trigger('click');
    await flushPromises();
    expect(drawer.props('initialTab')).toBe('detail');

    drawer.vm.$emit('navigate', 'agents');
    await flushPromises();
    expect(router.push).toHaveBeenCalledWith('/ai/agent');
    expect(drawer.props('open')).toBe(false);
  });

  it('只读用户卡片不渲染授权动作按钮', async () => {
    access.canEdit = false;
    const wrapper = mountPage();
    await flushPromises();
    const searchCard = cardByKey(wrapper, 'business:search_documents');
    expect(
      searchCard
        .findAll('button')
        .some((button: any) => button.text().includes('授权')),
    ).toBe(false);
  });

  it('勾选可授权工具后出现批量条，批量入口自动跳过内置工具并携带选中键', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const searchCard = cardByKey(wrapper, 'business:search_documents');
    await searchCard.find('input[type="checkbox"]').setValue(true);
    await flushPromises();
    expect(wrapper.find('[data-testid="batch-bar"]').text()).toContain(
      '已选 1 个工具',
    );

    await cardByKey(wrapper, 'builtin:get_current_user').vm.$emit(
      'toggleSelect',
      'builtin:get_current_user',
      true,
    );
    await flushPromises();
    expect(wrapper.find('[data-testid="batch-bar"]').text()).toContain(
      '已选 2 个工具',
    );

    const addButton = wrapper
      .findAll('[data-testid="batch-bar"] button')
      .find((button: any) => button.text().includes('添加到角色'));
    await addButton?.trigger('click');
    await flushPromises();

    expect(messageSpies.warning).toHaveBeenCalledWith(
      '已自动跳过 1 个免授权内置工具',
    );
    const modal = wrapper.findComponent({ name: 'ToolBatchGrantModal' });
    expect(modal.props('open')).toBe(true);
    expect(modal.props('action')).toBe('add');
    expect(modal.props('toolKeys')).toEqual(['business:search_documents']);
    expect(wrapper.find('[data-testid="batch-bar"]').text()).toContain(
      '已选 1 个工具',
    );
  });

  it('批量弹窗提交完成后清空勾选并静默刷新工具清单', async () => {
    const wrapper = mountPage();
    await flushPromises();
    const searchCard = cardByKey(wrapper, 'business:search_documents');
    await searchCard.find('input[type="checkbox"]').setValue(true);
    await flushPromises();

    const addButton = wrapper
      .findAll('[data-testid="batch-bar"] button')
      .find((button: any) => button.text().includes('添加到角色'));
    await addButton?.trigger('click');
    await flushPromises();

    const modal = wrapper.findComponent({ name: 'ToolBatchGrantModal' });
    modal.vm.$emit('submitted', {
      addedCount: 1,
      changedToolCount: 1,
      removedCount: 0,
    });
    await flushPromises();

    expect(api.getAiToolList).toHaveBeenCalledTimes(2);
    expect(wrapper.find('[data-testid="batch-bar"]').exists()).toBe(false);
  });

  it('切换到按角色批量配置前确保全量已加载，有未保存修改时切换需确认', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper
      .find('[data-testid="tool-mode"] [data-option="role"]')
      .trigger('click');
    await flushPromises();

    expect(api.getAiToolList).toHaveBeenCalledTimes(1);
    const roleAssignment = wrapper.findComponent({
      name: 'RoleToolAssignment',
    });
    expect(roleAssignment.exists()).toBe(true);
    expect(roleAssignment.props('tools')).toHaveLength(4);

    roleAssignment.vm.$emit('dirty', true);
    await flushPromises();
    await wrapper
      .find('[data-testid="tool-mode"] [data-option="tool"]')
      .trigger('click');
    await flushPromises();

    expect(windowModalConfirm).toHaveBeenCalledTimes(1);
    expect(wrapper.findComponent({ name: 'RoleToolAssignment' }).exists()).toBe(
      true,
    );

    const confirmOptions = windowModalConfirm.mock.calls[0]?.[0];
    confirmOptions.onOk();
    await flushPromises();
    expect(toolCards(wrapper)).toHaveLength(4);
  });

  it('角色批量配置保存中禁止切换工作模式', async () => {
    const wrapper = mountPage();
    await flushPromises();
    await wrapper
      .find('[data-testid="tool-mode"] [data-option="role"]')
      .trigger('click');
    await flushPromises();
    const roleAssignment = wrapper.findComponent({
      name: 'RoleToolAssignment',
    });
    roleAssignment.vm.$emit('busy', true);
    await flushPromises();

    await wrapper
      .find('[data-testid="tool-mode"] [data-option="tool"]')
      .trigger('click');
    await flushPromises();

    expect(windowModalConfirm).not.toHaveBeenCalled();
    expect(wrapper.findComponent({ name: 'RoleToolAssignment' }).exists()).toBe(
      true,
    );
  });

  it('加载失败时展示错误面板并弹出错误提示', async () => {
    api.getAiToolList.mockRejectedValueOnce(new Error('清单服务不可用'));
    const wrapper = mountPage();
    await flushPromises();

    expect(messageSpies.error).toHaveBeenCalledWith('清单服务不可用');
    expect(wrapper.find('[data-testid="card-error"]').exists()).toBe(true);
  });

  it('按路由 query 初始化筛选：合法枚举生效并直接按筛选加载首屏', async () => {
    route.path = '/ai/tool';
    route.query = {
      category: 'mcp',
      grantState: 'superAdminOnly',
      keyword: 'weather',
    };
    const wrapper = mountPage();
    await flushPromises();

    const filterBar = wrapper.findComponent({ name: 'ToolFilterBar' });
    expect(filterBar.props('filters')).toEqual({
      category: 'mcp',
      effect: 'all',
      grantState: 'superAdminOnly',
      keyword: 'weather',
      sort: 'default',
    });
    expect(
      toolCards(wrapper).map((card: any) => card.props('record').name),
    ).toEqual(['weather_query']);
    expect(
      wrapper.findAll('[data-group-header]').map((header) => header.text()),
    ).toEqual(['天气服务(1)']);
    expect(router.replace).not.toHaveBeenCalled();
  });

  it('路由 query 中的非法枚举值回落默认筛选，不发起地址栏改写', async () => {
    route.query = { category: 'unknown', grantState: 'unknown' };
    const wrapper = mountPage();
    await flushPromises();

    const filterBar = wrapper.findComponent({ name: 'ToolFilterBar' });
    expect(filterBar.props('filters')).toEqual({
      category: 'all',
      effect: 'all',
      grantState: 'all',
      keyword: '',
      sort: 'default',
    });
    expect(toolCards(wrapper)).toHaveLength(4);
    expect(router.replace).not.toHaveBeenCalled();
  });

  it('筛选变更写回路由 query：仅写非默认值并保留无关 query 键', async () => {
    route.path = '/ai/tool';
    route.query = { tab: 'grants' };
    const wrapper = mountPage();
    await flushPromises();
    const filterBar = wrapper.findComponent({ name: 'ToolFilterBar' });

    filterBar.vm.$emit('update:filters', {
      category: 'business',
      effect: 'all',
      grantState: 'granted',
      keyword: ' 文档 ',
      sort: 'default',
    });
    await flushPromises();
    expect(router.replace).toHaveBeenLastCalledWith({
      path: '/ai/tool',
      query: {
        category: 'business',
        grantState: 'granted',
        keyword: '文档',
        tab: 'grants',
      },
    });

    filterBar.vm.$emit('update:filters', {
      category: 'all',
      effect: 'all',
      grantState: 'all',
      keyword: '',
      sort: 'default',
    });
    await flushPromises();
    expect(router.replace).toHaveBeenLastCalledWith({
      path: '/ai/tool',
      query: { tab: 'grants' },
    });
  });
});
