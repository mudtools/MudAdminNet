import type { ID } from '@/api/common';
import type { Menu } from '@/api/system/menu/model';

import { describe, expect, it } from 'vitest';

import {
  buildBusinessAppMenuTree,
  canSaveMenuSelection,
  collectDisabledMenuIds,
  filterSelectableMenuIds,
  isMenuSelectionDirty,
} from '../menus-tree';

function menu(partial: Partial<Menu> & { menuId: ID }): Menu {
  return {
    createTime: '',
    menuName: `菜单${partial.menuId}`,
    menuType: 'C',
    parentId: 0,
    status: '0',
    ...partial,
  } as Menu;
}

function first<T>(items: T[]): T {
  const [item] = items;
  if (!item) {
    throw new Error('缺少节点');
  }
  return item;
}

describe('业务应用菜单树禁用传播', () => {
  it('停用祖先保留为路径节点，并禁用整棵子树', () => {
    const tree = buildBusinessAppMenuTree(
      [
        menu({ menuId: 1, menuName: '目录A', menuType: 'M', status: '1' }),
        menu({ menuId: 2, parentId: 1, businessAppId: 9 }),
      ],
      9,
      { disabled: (name) => `${name}（已停用）` },
    );

    const root = first(tree);
    expect(root.label).toBe('目录A（已停用）');
    expect(root.disableCheckbox).toBe(true);
    expect(root.children?.[0]?.disableCheckbox).toBe(true);
    expect(collectDisabledMenuIds(tree)).toEqual(['1', '2']);
  });

  it('其他应用占用的目录向其子树传播禁用', () => {
    const tree = buildBusinessAppMenuTree(
      [
        menu({ menuId: 1, menuType: 'M', businessAppId: 99 }),
        menu({ menuId: 2, parentId: 1 }),
      ],
      9,
      { ownedByOther: (name) => `${name}（已归属其他应用）` },
    );

    expect(tree[0]?.label).toBe('菜单1（已归属其他应用）');
    expect(tree[0]?.disableCheckbox).toBe(true);
    expect(tree[0]?.children?.[0]?.disableCheckbox).toBe(true);
  });

  it('未归属公共目录与本应用目录均可勾选', () => {
    const tree = buildBusinessAppMenuTree(
      [
        menu({ menuId: 1, menuType: 'M', businessAppId: null }),
        menu({ menuId: 2, parentId: 1 }),
        menu({ menuId: 3, menuType: 'M', businessAppId: 9 }),
      ],
      9,
    );

    expect(collectDisabledMenuIds(tree)).toEqual([]);
    expect(tree[0]?.children?.[0]?.disableCheckbox).toBe(false);
  });

  it('初始化勾选集合时剔除不可选菜单', () => {
    expect(filterSelectableMenuIds(['1', '2', '0', 'not-id'], ['2'])).toEqual([
      '1',
    ]);
  });
});

describe('业务应用菜单保存口径', () => {
  it('已发布应用不允许清空；草稿/下架允许清空', () => {
    expect(canSaveMenuSelection('published', 0)).toBe(false);
    expect(canSaveMenuSelection('published', 1)).toBe(true);
    expect(canSaveMenuSelection('draft', 0)).toBe(true);
    expect(canSaveMenuSelection('offline', 0)).toBe(true);
  });

  it('未保存变更比较与顺序无关', () => {
    expect(isMenuSelectionDirty(['2', '1'], ['1', '2'])).toBe(false);
    expect(isMenuSelectionDirty(['1'], ['1', '2'])).toBe(true);
  });
});
