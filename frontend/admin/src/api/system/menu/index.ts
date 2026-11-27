import type { ID, IDS } from '@/api/common';
import type { MenuDomain } from '@mud/foundation';

import type { Menu, MenuOption, MenuQuery, MenuResp } from './model';

import { runtime } from '@/runtime';

enum Api {
  menuList = '/system/menu/list',
  menuTreeSelect = '/system/menu/treeselect',
  roleMenuTree = '/system/menu/roleMenuTreeselect',
  root = '/system/menu',
}

/**
 * 菜单列表
 * @param params 参数
 * @returns 列表
 */
export function menuList(params?: MenuQuery) {
  return runtime.http.get<Menu[]>(Api.menuList, { params });
}

/**
 * 菜单详情
 * @param menuId 菜单id
 * @returns 菜单详情
 */
export function menuInfo(menuId: ID) {
  return runtime.http.get<Menu>(`${Api.root}/${menuId}`);
}

/**
 * 菜单新增
 * @param data 参数
 */
export function menuAdd(data: Partial<Menu>) {
  return runtime.http.postWithMsg<void>(Api.root, data);
}

/**
 * 菜单更新
 * @param data 参数
 */
export function menuUpdate(data: Partial<Menu>) {
  return runtime.http.putWithMsg<void>(Api.root, data);
}

/**
 * 菜单删除
 * @param menuIds ids
 */
export function menuRemove(menuIds: IDS) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${menuIds}`);
}

/**
 * 返回对应角色在指定域的菜单树与勾选集合
 * @param roleId 角色id
 * @param domain 菜单所属域（admin/biz）
 * @returns resp
 */
export function roleMenuTreeSelect(roleId: ID, domain: MenuDomain) {
  return runtime.http.get<MenuResp>(`${Api.roleMenuTree}/${roleId}`, {
    params: { domain },
  });
}

/**
 * 下拉框使用  返回所有的菜单（可按域裁剪）
 * @param domain 菜单所属域
 * @returns []
 */
export function menuTreeSelect(domain?: MenuDomain) {
  return runtime.http.get<MenuOption[]>(Api.menuTreeSelect, {
    params: domain ? { domain } : undefined,
  });
}

/**
 * 批量删除菜单
 * @param menuIds 菜单ids
 * @returns void
 */
export function menuCascadeRemove(menuIds: IDS) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/cascade/${menuIds}`);
}
