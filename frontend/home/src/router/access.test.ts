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
    getRouters.mockResolvedValue([
      {
        children: [
          {
            businessAppId: '1761400000000020001',
            component: 'workflow/task/taskWaiting',
            domain: 'biz',
            menuId: '2',
            menuName: '我的待办',
            menuType: 'C',
            meta: { title: '我的待办' },
            mobile: true,
            name: 'taskWaiting',
            parentId: '1',
            path: 'taskWaiting',
          },
        ],
        component: null,
        domain: 'biz',
        menuId: '1',
        menuName: '我的任务',
        menuType: 'M',
        name: 'task',
        parentId: '0',
        path: 'task',
      },
      {
        component: 'system/user/index',
        domain: 'admin',
        menuId: '3',
        menuName: '用户管理',
        menuType: 'C',
        name: 'user',
        parentId: '0',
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
});
