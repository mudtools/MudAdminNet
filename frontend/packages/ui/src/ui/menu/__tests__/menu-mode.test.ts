import type { MenuRecordRaw } from '@mud/stores';

import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import MenuView from '../menu.vue';

vi.mock('@mud/ui/locales', () => ({
  useMudI18n: () => ({
    t: (key: string) =>
      key.startsWith('menu.group.') ? `分组:${key.slice(11)}` : key,
  }),
}));

vi.mock('../hooks/use-menu-scroll', () => ({
  useMenuScroll: vi.fn(),
}));

vi.mock('../sub-menu.vue', () => ({
  default: {
    name: 'SubMenuStub',
    props: ['menu'],
    template:
      '<li class="sub-stub" :data-name="menu.name">{{ menu.name }}</li>',
  },
}));

vi.mock('antdv-next', () => ({
  Menu: {
    name: 'MenuStub',
    props: [
      'mode',
      'inlineCollapsed',
      'triggerSubMenuAction',
      'overflowedIndicatorPopupClassName',
      'builtinPlacements',
    ],
    template: `
      <ul
        class="menu-stub"
        :data-mode="mode"
        :data-trigger="triggerSubMenuAction"
        :data-overflow-cls="overflowedIndicatorPopupClassName"
        :data-shift-y="builtinPlacements?.rightTop?.overflow?.shiftY"
      >
        <slot />
      </ul>
    `,
  },
  MenuItem: {
    name: 'MenuItemStub',
    template: '<li class="item-stub"><slot /></li>',
  },
}));

const MENUS = [
  { name: 'menu.overview', path: '/overview', group: 'overview' },
  { name: 'menu.ai', path: '/ai', group: 'ai' },
  { name: 'menu.system', path: '/system', group: 'ai' },
] as unknown as MenuRecordRaw[];

describe('MenuView 模式差异', () => {
  it('垂直侧栏按 group 插入分组标题，水平菜单不插入分组占位且启用 hover 触发', () => {
    const vertical = mount(MenuView, {
      props: { menus: MENUS, mode: 'vertical' },
    });
    expect(vertical.findAll('.mud-side-cap')).toHaveLength(2);
    expect(vertical.find('.menu-stub').attributes('data-mode')).toBe('inline');
    expect(vertical.find('.menu-stub').attributes('data-trigger')).toBe(
      'click',
    );
    expect(
      vertical.find('.menu-stub').attributes('data-overflow-cls'),
    ).toBeUndefined();

    const horizontal = mount(MenuView, {
      props: { menus: MENUS, mode: 'horizontal' },
    });
    expect(horizontal.findAll('.mud-side-cap')).toHaveLength(0);
    expect(horizontal.findAll('.sub-stub')).toHaveLength(3);
    expect(horizontal.find('.menu-stub').attributes('data-mode')).toBe(
      'horizontal',
    );
    expect(horizontal.find('.menu-stub').attributes('data-trigger')).toBe(
      'hover',
    );
    expect(horizontal.find('.menu-stub').attributes('data-overflow-cls')).toBe(
      'vben-horizontal-menu-overflow-popup',
    );
    expect(horizontal.find('.menu-stub').attributes('data-shift-y')).toBe(
      'true',
    );
  });

  it('折叠侧栏使用 hover 弹出子菜单', () => {
    const collapsed = mount(MenuView, {
      props: { menus: MENUS, mode: 'vertical', collapse: true },
    });
    expect(collapsed.find('.menu-stub').attributes('data-trigger')).toBe(
      'hover',
    );
  });
});
