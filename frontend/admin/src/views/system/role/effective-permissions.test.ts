import type { MenuOption } from '@/api/system/menu/model';

import type { EffectivePermissionsResult } from './effective-permissions';

import { describe, expect, it } from 'vitest';

import { buildEffectivePermissions } from './effective-permissions';

const dependencies = {
  'system:role:edit': ['system:role:query'],
  'system:user:edit': [
    'system:user:query',
    'system:role:query',
    'system:post:query',
  ],
};

/** 系统管理 / 角色管理 / （角色新增、角色修改、角色查询） */
const adminMenus = [
  {
    children: [
      {
        children: [
          {
            children: [],
            id: 20,
            label: '角色新增',
            menuType: 'F',
            parentId: 11,
            perms: 'system:role:add',
          },
          {
            children: [],
            id: 21,
            label: '角色修改',
            menuType: 'F',
            parentId: 11,
            perms: 'system:role:edit',
          },
          {
            children: [],
            id: 22,
            label: '角色查询',
            menuType: 'F',
            parentId: 11,
            perms: 'system:role:query',
          },
        ],
        id: 11,
        label: '角色管理',
        menuType: 'C',
        parentId: 1,
        perms: 'system:role',
      },
    ],
    id: 1,
    label: '系统管理',
    menuType: 'M',
    parentId: 0,
  },
] as unknown as MenuOption[];

function build(
  checkedKeys: (number | string)[],
  dataScope = '1',
  deptIds: (number | string)[] = [],
): EffectivePermissionsResult {
  return buildEffectivePermissions({
    dataScope,
    dependencies,
    deptIds,
    domains: [
      { checkedKeys, domain: 'admin', menus: adminMenus },
      { checkedKeys: [], domain: 'biz', menus: [] },
    ],
  });
}

describe('buildEffectivePermissions', () => {
  it('按一级菜单分组，菜单与按钮分开计数', () => {
    const result = build([1, 11, 21]);

    const group = result.groups.find((item) => item.module === '系统管理');
    expect(group).toBeTruthy();
    expect(group?.menus.map((item) => item.id)).toEqual([1, 11]);
    expect(group?.buttons.map((item) => item.id)).toEqual([21, 22]);
    expect(group?.domain).toBe('admin');
  });

  it('依赖未勾选时标记为自动补齐并给出明细', () => {
    const result = build([11, 21]);

    expect(result.autoAdded).toEqual([
      { code: 'system:role:query', source: 'system:role:edit' },
    ]);
    const query = result.groups[0]?.buttons.find((item) => item.id === 22);
    expect(query?.auto).toBe(true);
    expect(query?.perms).toBe('system:role:query');
  });

  it('依赖已勾选时不再标记自动补齐', () => {
    const result = build([11, 21, 22]);

    expect(result.autoAdded).toEqual([]);
    expect(result.groups[0]?.buttons.find((item) => item.id === 22)?.auto).toBe(
      false,
    );
  });

  it('依赖目标不在本域树内时跳过补齐，不制造噪音', () => {
    const result = buildEffectivePermissions({
      dependencies,
      deptIds: [],
      domains: [
        {
          checkedKeys: [1, 11, 31],
          domain: 'admin',
          menus: [
            {
              children: [
                {
                  children: [
                    {
                      children: [],
                      id: 31,
                      label: '用户修改',
                      menuType: 'F',
                      parentId: 12,
                      perms: 'system:user:edit',
                    },
                    {
                      children: [],
                      id: 32,
                      label: '用户查询',
                      menuType: 'F',
                      parentId: 12,
                      perms: 'system:user:query',
                    },
                  ],
                  id: 12,
                  label: '用户管理',
                  menuType: 'C',
                  parentId: 1,
                  perms: 'system:user',
                },
              ],
              id: 1,
              label: '系统管理',
              menuType: 'M',
              parentId: 0,
            },
          ] as unknown as MenuOption[],
        },
      ],
    });

    expect(result.autoAdded).toEqual([
      { code: 'system:user:query', source: 'system:user:edit' },
    ]);
    const buttonIds = result.groups.flatMap((group) =>
      group.buttons.map((item) => item.id),
    );
    expect(buttonIds).toEqual([31, 32]);
    const query = result.groups[0]?.buttons.find((item) => item.id === 32);
    expect(query?.auto).toBe(true);
  });

  it('勾选的菜单自身带权限码时也参与依赖展开', () => {
    // 与后端 GetMenuPermsAsync 同口径：隐藏 C 菜单也可能携带写权限码
    const result = buildEffectivePermissions({
      dependencies,
      deptIds: [],
      domains: [
        {
          checkedKeys: [11],
          domain: 'admin',
          menus: [
            {
              children: [
                {
                  children: [],
                  id: 21,
                  label: '角色修改',
                  menuType: 'F',
                  parentId: 11,
                  perms: 'system:role:edit',
                },
                {
                  children: [],
                  id: 22,
                  label: '角色查询',
                  menuType: 'F',
                  parentId: 11,
                  perms: 'system:role:query',
                },
              ],
              id: 11,
              label: '分配用户',
              menuType: 'C',
              parentId: 1,
              perms: 'system:role:edit',
            },
          ] as unknown as MenuOption[],
        },
      ],
    });

    expect(result.autoAdded).toEqual([
      { code: 'system:role:query', source: 'system:role:edit' },
    ]);
    const query = result.groups[0]?.buttons.find((item) => item.id === 22);
    expect(query?.auto).toBe(true);
  });

  it('输出数据范围摘要', () => {
    const result = build([11], '2', [5, 6]);

    expect(result.dataScope).toBe('2');
    expect(result.deptCount).toBe(2);
  });

  it('未勾选任何节点时不产生分组', () => {
    const result = build([]);

    expect(result.groups).toEqual([]);
    expect(result.autoAdded).toEqual([]);
    expect(result.dataScope).toBe('1');
  });
});
