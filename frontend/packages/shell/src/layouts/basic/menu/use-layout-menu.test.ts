import type { MenuRecordRaw } from '@mud/stores';

import { nextTick } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useLayoutMenu } from './use-layout-menu';

const runtime = vi.hoisted(() => ({
  menus: [
    {
      children: [
        { parents: ['/root'], path: '/root/child' },
        { parents: ['/root'], path: '/root/other' },
      ],
      path: '/root',
    },
    {
      children: [{ parents: ['/other'], path: '/other/child' }],
      path: '/other',
    },
  ] as unknown as MenuRecordRaw[],
  preferences: {
    app: { layout: 'mixed-nav' },
    navigation: { split: true },
    sidebar: {
      autoActivateChild: true,
      enable: true,
      expandOnHover: false,
    },
  },
  push: vi.fn(),
  route: { meta: {} as Record<string, unknown>, path: '/root/child' },
}));

vi.mock('@mud/core/preferences', async () => {
  const { computed, reactive } = await import('vue');
  const preferences = reactive(runtime.preferences);
  runtime.preferences = preferences;
  return {
    usePreferences: () => ({
      isHeaderMixedNav: computed(
        () => preferences.app.layout === 'header-mixed-nav',
      ),
      isMixedNav: computed(() => preferences.app.layout === 'mixed-nav'),
      isMobile: computed(() => false),
      preferences,
    }),
  };
});

vi.mock('vue-router', () => ({
  useRoute: () => runtime.route,
  useRouter: () => ({
    push: runtime.push,
    resolve: (path: string) => ({ href: path, meta: {} }),
  }),
}));

vi.mock('../../../context', () => ({
  useShell: () => ({
    openWindow: vi.fn(),
    useAccessStore: () => ({ accessMenus: runtime.menus }),
  }),
}));

beforeEach(() => {
  runtime.push.mockClear();
  runtime.preferences.app.layout = 'mixed-nav';
});

describe('useLayoutMenu', () => {
  it('按混合菜单切分布局计算头部/侧边菜单与激活项', () => {
    const menu = useLayoutMenu();

    expect(menu.headerMenus.value.map((item) => item.path)).toEqual([
      '/root',
      '/other',
    ]);
    expect(menu.headerMenus.value[0]?.children).toEqual([]);
    expect(menu.sidebarMenus.value.map((item) => item.path)).toEqual([
      '/root/child',
      '/root/other',
    ]);
    expect(menu.mixHeaderMenus.value[0]?.children).toEqual([]);
    expect(menu.sidebarVisible.value).toBe(true);
    expect(menu.sidebarActive.value).toBe('/root/child');
    expect(menu.headerActive.value).toBe('/root');
    // 切分模式下头部菜单已裁掉子级，扩展菜单不展示二级内容（与旧版 mixHeaderMenus 数据源一致）
    expect(menu.extraMenus.value).toEqual([]);
    expect(menu.extraActiveMenu.value).toBe('');
    expect(menu.sidebarExtraVisible.value).toBe(false);
  });

  it('混合菜单与侧边展开共享同一份最近激活子菜单映射', async () => {
    const menu = useLayoutMenu();
    const rootMenu = runtime.menus[0];
    if (!rootMenu) throw new Error('缺少模拟根菜单');

    menu.handleMenuOpen('/root', ['/root']);
    expect(runtime.push).toHaveBeenCalledWith({
      path: '/root/child',
      query: {},
    });

    runtime.push.mockClear();
    await menu.handleMixedMenuSelect(rootMenu);
    expect(runtime.push).toHaveBeenCalledWith({
      path: '/root/child',
      query: {},
    });
    expect(menu.sidebarExtraVisible.value).toBe(true);
  });

  it('切分模式下点击头部菜单更新侧边分组，垂直模式直接导航', () => {
    const menu = useLayoutMenu();

    menu.handleMenuSelect('/root', 'horizontal');
    expect(menu.sidebarMenus.value.map((item) => item.path)).toEqual([
      '/root/child',
      '/root/other',
    ]);

    runtime.push.mockClear();
    menu.handleMenuSelect('/other', 'vertical');
    expect(runtime.push).toHaveBeenCalledWith({
      path: '/other',
      query: {},
    });
  });

  it('侧边混合布局从完整菜单推导扩展菜单并响应布局切换', async () => {
    runtime.preferences.app.layout = 'sidebar-mixed-nav';
    await nextTick();
    const menu = useLayoutMenu();

    expect(menu.headerMenus.value[0]?.children).toHaveLength(2);
    expect(menu.extraMenus.value.map((item) => item.path)).toEqual([
      '/root/child',
      '/root/other',
    ]);
    expect(menu.extraActiveMenu.value).toBe('/root');
  });

  it('鼠标移入与移出按菜单或路由重新计算扩展菜单', async () => {
    runtime.preferences.app.layout = 'sidebar-mixed-nav';
    await nextTick();
    const menu = useLayoutMenu();
    const child = runtime.menus[0]?.children?.[0];
    if (!child) throw new Error('缺少模拟子菜单');

    menu.handleMenuMouseEnter(child);
    expect(menu.extraMenus.value).toEqual([]);
    expect(menu.extraActiveMenu.value).toBe('/root');

    menu.handleSideMouseLeave();
    expect(menu.extraMenus.value.map((item) => item.path)).toEqual([
      '/root/child',
      '/root/other',
    ]);

    menu.handleDefaultSelect(child);
    expect(menu.extraActiveMenu.value).toBe('/root');
  });
});
