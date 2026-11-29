import { createMemoryHistory, createRouter } from 'vue-router';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { generateAccess, removeGeneratedRoutes } from './access';

const getRouters = vi.hoisted(() => vi.fn());

vi.mock('@/api', () => ({ getRouters }));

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
});
