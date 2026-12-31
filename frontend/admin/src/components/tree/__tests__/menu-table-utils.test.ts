import type { MenuOption } from '@/api/system/menu/model';

import { describe, expect, it } from 'vitest';

import { menusWithPermissions } from '../src/helper';
import {
  collectCheckedKeys,
  countCheckedKeys,
  filterVisibleIds,
  indexMenuNodes,
} from '../src/menu-table-utils';

const menu = (
  id: number,
  label: string,
  menuType: string,
  extra: Partial<MenuOption> = {},
): MenuOption => ({
  children: [],
  icon: '#',
  id,
  key: String(id),
  label,
  menuType,
  parentId: 0,
  weight: 0,
  ...extra,
});

const menus: MenuOption[] = [
  menu(1, '系统管理', 'M', {
    children: [
      menu(2, '用户管理', 'C', {
        children: [menu(3, '新增', 'F', { perms: 'system:user:add' })],
        perms: 'system:user:list',
      }),
    ],
  }),
  menu(4, '关于', 'C'),
];

describe('菜单选择表格工具函数', () => {
  it('关键词过滤保留命中节点的祖先链，空关键词返回 null', () => {
    const tree = structuredClone(menus);
    menusWithPermissions(tree);
    expect(filterVisibleIds(tree as any, '  ')).toBeNull();

    const byPerm = filterVisibleIds(tree as any, 'user:add');
    expect(byPerm).toEqual(new Set([1, 2]));

    const byLabel = filterVisibleIds(tree as any, '关于');
    expect(byLabel).toEqual(new Set([4]));
  });

  it('索引菜单与按钮节点并分别计数', () => {
    const tree = structuredClone(menus);
    menusWithPermissions(tree);
    const menuIds = new Set<number | string>();
    const buttonIds = new Set<number | string>();
    indexMenuNodes(tree as any, menuIds, buttonIds);
    expect([...menuIds].sort()).toEqual([1, 2, 4]);
    expect([...buttonIds].sort()).toEqual([3]);

    expect(countCheckedKeys([1, 2, 3, 4], menuIds, buttonIds)).toEqual({
      buttons: 1,
      menus: 3,
    });
  });

  it('节点关联时补齐父节点，独立时合并勾选行与勾选权限', () => {
    const linked = collectCheckedKeys({
      allRecords: [],
      association: true,
      checkedRecords: [{ id: 2, label: '用户管理', menuType: 'C' } as any],
      menus,
    });
    expect(linked.sort()).toEqual([1, 2]);

    const independent = collectCheckedKeys({
      allRecords: [
        {
          id: 2,
          label: '用户管理',
          menuType: 'C',
          permissions: [
            { checked: true, id: 3, label: '新增' },
            { checked: false, id: 5, label: '编辑' },
          ],
        } as any,
      ],
      association: false,
      checkedRecords: [{ id: 4, label: '关于', menuType: 'C' } as any],
      menus,
    });
    expect(independent.sort()).toEqual([3, 4]);
  });
});
