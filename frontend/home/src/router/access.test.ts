import type { Component } from 'vue';

import { createApp } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { generateAccess, removeGeneratedRoutes } from './access';
import { componentViews } from './component-views';
import workflowRoutes from './routes/modules/workflow';

const getRouters = vi.hoisted(() => vi.fn());

vi.mock('@/api', () => ({ getRouters }));
vi.mock('@/views/workflow/leave/start.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'LeaveStartRouteTest',
      render: () => h('div', { 'data-leave-start': true }),
    },
  };
});

function createTestRouter() {
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      {
        component: { render: () => null },
        name: 'Root',
        path: '/',
        children: [],
      },
    ],
  });
}

describe('业务端动态菜单', () => {
  beforeEach(() => {
    getRouters.mockReset();
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('只挂载业务域菜单并保留父子路径与正式元数据', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {});
    // 契约与后端 RouterVo 一致：只有 path/component/meta/domain/mobile 等字段
    getRouters.mockResolvedValue([
      {
        children: [
          {
            businessAppId: '1761400000000020001',
            component: 'workflow/task/taskWaiting',
            domain: 'biz',
            meta: { title: '我的待办' },
            mobile: true,
            name: 'taskWaiting',
            path: 'taskWaiting',
          },
        ],
        component: 'Layout',
        domain: 'biz',
        meta: { title: '我的任务' },
        name: 'task',
        path: 'task',
      },
      {
        component: 'system/user/index',
        domain: 'admin',
        meta: { title: '用户管理' },
        name: 'user',
        path: 'system/user',
      },
    ]);
    const router = createTestRouter();

    const result = await generateAccess({ router, routes: [] });

    expect(router.hasRoute('task')).toBe(true);
    expect(router.hasRoute('taskWaiting')).toBe(true);
    expect(router.hasRoute('user')).toBe(false);
    expect(
      result.accessibleMenus.find((menu) => menu.name === '我的任务')
        ?.children?.[0],
    ).toMatchObject({
      name: '我的待办',
      path: '/task/taskWaiting',
    });
    expect(router.resolve('/task/taskWaiting').meta).toMatchObject({
      businessAppId: '1761400000000020001',
      domain: 'biz',
      mobile: true,
    });

    removeGeneratedRoutes();
    expect(router.hasRoute('task')).toBe(false);
  });

  it('一级菜单内部跳转（外层 path 为 /）不产生以菜单 ID 为标题的假目录', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {});
    // 后端 SysMenuPresentation.BuildRouters 对「一级 C 型菜单」输出 path="/" + meta 为空的外层，
    // 真实页面在唯一子节点里。原样下发会让侧栏多一层标题为菜单 ID 的目录。
    getRouters.mockResolvedValue([
      {
        children: [
          {
            component: 'ai/dialog/index',
            domain: 'biz',
            meta: { icon: 'lucide:bot', title: 'AI 对话' },
            mobile: true,
            name: 'Ai1761400000000000006',
            path: 'ai',
          },
        ],
        component: 'Layout',
        domain: 'biz',
        mobile: true,
        name: '1761400000000000006',
        path: '/',
      },
    ]);
    const router = createTestRouter();

    const result = await generateAccess({ router, routes: [] });

    expect(router.resolve('/ai').name).toBe('Ai1761400000000000006');
    expect(result.accessibleMenus).toHaveLength(1);
    expect(result.accessibleMenus[0]).toMatchObject({
      icon: 'lucide:bot',
      name: 'AI 对话',
      path: '/ai',
    });
    // 不再暴露以菜单 ID 为名的外层节点（假目录）
    expect(JSON.stringify(result.accessibleMenus)).not.toContain(
      '1761400000000000006',
    );

    removeGeneratedRoutes();
  });

  it('请假发起页注册为隐藏静态路由且不回退到 404', async () => {
    const errorSpy = vi.spyOn(console, 'error').mockImplementation(() => {});
    getRouters.mockResolvedValue([]);
    const router = createTestRouter();

    const result = await generateAccess({ router, routes: workflowRoutes });

    const resolved = router.resolve('/workflow/leave/start');
    expect(resolved.name).toBe('WorkflowLeaveStart');
    expect(resolved.meta).toMatchObject({
      domain: 'biz',
      hideInMenu: true,
    });
    expect(errorSpy.mock.calls.flat().join(' ')).not.toContain(
      '未找到对应组件',
    );
    expect(JSON.stringify(result.accessibleMenus)).not.toContain('请假申请');

    const loadComponent = resolved.matched.at(-1)?.components?.default;
    expect(loadComponent).toBeTypeOf('function');
    const loadedModule = await (
      loadComponent as () => Promise<Component | { default: Component }>
    )();
    const loaded =
      'default' in loadedModule ? loadedModule.default : loadedModule;
    const root = document.createElement('div');
    const app = createApp(loaded);
    try {
      app.mount(root);
      expect(root.querySelector('[data-leave-start]')).not.toBeNull();
    } finally {
      app.unmount();
    }

    removeGeneratedRoutes();
  });

  it('共享包页面按菜单 component 解析，不回退成 404 组件', async () => {
    const errorSpy = vi.spyOn(console, 'error').mockImplementation(() => {});
    // 发起流程的页面来自 @mud/workflow/views，不在业务端 views 目录下；
    // pageMap 的 key 少写 .vue 会让生成器匹配不到组件，静默换成 404 组件
    // （现象就是菜单能点、路由能进，整页却是 404）。
    getRouters.mockResolvedValue([
      {
        children: [
          {
            component: 'workflow/start/index',
            domain: 'biz',
            meta: { title: '发起流程' },
            mobile: true,
            name: 'start',
            path: 'start',
          },
        ],
        component: 'Layout',
        domain: 'biz',
        meta: { title: '我的任务' },
        name: 'task',
        path: 'task',
      },
    ]);
    const router = createTestRouter();

    await generateAccess({ router, routes: [] });

    expect(router.hasRoute('start')).toBe(true);
    expect(errorSpy.mock.calls.flat().join(' ')).not.toContain(
      '未找到对应组件',
    );
    expect(router.resolve('/task/start').name).toBe('start');

    removeGeneratedRoutes();
  });

  it('显式注册表覆盖后端业务域种子菜单的全部 component', async () => {
    const errorSpy = vi.spyOn(console, 'error').mockImplementation(() => {});
    // 与后端种子逐一对照：
    // - InstallSeedData（AI 对话 / AI 知识库）
    // - WorkflowInstallSeedContributor（发起流程 / 我的待办 / 我的已办 / 我的抄送 / 我发起的）
    // - DocumentLibraryInstallSeedContributor（我的文档 / 共享给我 / 最近访问 / 我的收藏 / 我的回收站）
    // 新增业务菜单时先补后端种子，再同步 component-views.ts，否则本用例会红。
    const seedComponents = [
      'ai/dialog/index',
      'ai/knowledge/index',
      'document/favorite/index',
      'document/list/index',
      'document/recent/index',
      'document/recycle/index',
      'document/shared/index',
      'workflow/start/index',
      'workflow/task/myDocument',
      'workflow/task/taskCopyList',
      'workflow/task/taskFinish',
      'workflow/task/taskWaiting',
    ];

    for (const key of seedComponents) {
      expect(componentViews[`${key}.vue`], `缺少视图注册：${key}`).toBeTypeOf(
        'function',
      );
    }

    getRouters.mockResolvedValue(
      seedComponents.map((component, index) => ({
        component,
        domain: 'biz',
        meta: { title: `菜单${index}` },
        name: `seed${index}`,
        path: `seed${index}`,
      })),
    );
    const router = createTestRouter();

    await generateAccess({ router, routes: [] });

    for (const [index, component] of seedComponents.entries()) {
      expect(router.hasRoute(`seed${index}`), `路由未生成：${component}`).toBe(
        true,
      );
    }
    expect(errorSpy.mock.calls.flat().join(' ')).not.toContain(
      '未找到对应组件',
    );

    removeGeneratedRoutes();
  });
});
