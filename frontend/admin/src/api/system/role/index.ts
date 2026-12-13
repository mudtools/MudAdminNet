import type { ID, IDS, PageQuery, PageResult } from '@/api/common';
import type { MenuDomain } from '@mud/foundation';

import type { MenuResp } from '../menu/model';
import type { User } from '../user/model';
import type { DeptResp, Role } from './model';

import { commonExport } from '@/api/helper';
import { runtime } from '@/runtime';

enum Api {
  roleAllocatedList = '/system/role/authUser/allocatedList',
  roleAuthCancel = '/system/role/authUser/cancel',
  roleAuthCancelAll = '/system/role/authUser/cancelAll',
  roleAuthSelectAll = '/system/role/authUser/selectAll',
  roleChangeStatus = '/system/role/changeStatus',
  roleDataScope = '/system/role/data-scope',
  roleDeptTree = '/system/role/deptTree',
  roleExport = '/system/role/export',
  roleExportPdf = '/system/role/exportPdf',
  roleList = '/system/role/list',
  roleMenus = '/system/role/menus',
  roleOptionSelect = '/system/role/optionselect',
  roleUnallocatedList = '/system/role/authUser/unallocatedList',
  root = '/system/role',
}

/**
 * 查询角色分页列表
 * @param params 搜索条件
 * @returns 分页列表
 */
export function roleList(params?: PageQuery) {
  return runtime.http.get<PageResult<Role>>(Api.roleList, { params });
}

/**
 * 导出角色信息
 * @param data 查询参数
 * @returns blob
 */
export function roleExport(data: Partial<Role>) {
  return commonExport(Api.roleExport, data);
}

/**
 * 导出角色 PDF
 * @param data data
 * @returns blob
 */
export function roleExportPdf(data: Partial<Role>) {
  return commonExport(Api.roleExportPdf, data);
}

/**
 * 查询角色信息
 * @param roleId 角色id
 * @returns 角色信息
 */
export function roleInfo(roleId: ID) {
  return runtime.http.get<Role>(`${Api.root}/${roleId}`);
}

/**
 * 角色新增
 * @param data 参数
 * @returns void
 */
export function roleAdd(data: Partial<Role>) {
  return runtime.http.postWithMsg<void>(Api.root, data);
}

/**
 * 角色更新
 * @param data 参数
 * @returns void
 */
export function roleUpdate(data: Partial<Role>) {
  return runtime.http.putWithMsg<void>(Api.root, data);
}

/**
 * 修改角色状态
 * @param data 参数
 * @returns void
 */
export function roleChangeStatus(data: Partial<Role>) {
  const requestData = {
    roleId: data.roleId,
    status: data.status,
  };
  return runtime.http.putWithMsg<void>(Api.roleChangeStatus, requestData);
}

/**
 * 角色删除
 * @param roleIds ids
 * @returns void
 */
export function roleRemove(roleIds: IDS) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${roleIds}`);
}

/**
 * 按域重建角色菜单授权（只影响 data.domain 域，返回提交后的新版本号）
 * @param data 角色、域、菜单集合与乐观锁版本
 * @returns 新版本号（供连续保存其他页签时回写）
 */
export function roleSetMenus(data: {
  domain: MenuDomain;
  menuCheckStrictly?: boolean;
  menuIds: ID[];
  roleId: ID;
  roleName?: string;
  version?: number;
}) {
  return runtime.http.put<number>(Api.roleMenus, data);
}

/**
 * 更新角色数据权限（数据范围 + 自定义部门范围，返回提交后的新版本号）
 * @param data 角色、数据范围与乐观锁版本
 * @returns 新版本号
 */
export function roleSetDataScope(data: {
  dataScope?: string;
  deptCheckStrictly?: boolean;
  deptIds: ID[];
  roleId: ID;
  roleName?: string;
  version?: number;
}) {
  return runtime.http.put<number>(Api.roleDataScope, data);
}

/**
 * 角色下拉选项（仅正常状态的角色，可按 id 过滤）
 * @param params 角色 id 过滤
 * @returns 角色精简列表
 */
export function roleOptionSelect(params?: { roleIds?: IDS }) {
  return runtime.http.get<Role[]>(Api.roleOptionSelect, { params });
}

/**
 * 已分配角色的用户分页
 * @param params 请求参数
 * @returns 分页
 */
export function roleAllocatedList(params?: PageQuery) {
  return runtime.http.get<PageResult<User>>(Api.roleAllocatedList, { params });
}

/**
 * 未授权的用户
 * @param params
 * @returns void
 */
export function roleUnallocatedList(params: any) {
  return runtime.http.get<PageResult<User>>(Api.roleUnallocatedList, {
    params,
  });
}

/**
 * 取消用户角色授权
 * @returns void
 */
export function roleAuthCancel(data: { roleId: ID; userId: ID }) {
  return runtime.http.putWithMsg<void>(Api.roleAuthCancel, data);
}

/**
 * 批量取消授权
 * @param roleId 角色ID
 * @param userIds 用户ID集合
 * @returns void
 */
export function roleAuthCancelAll(roleId: ID, userIds: IDS) {
  return runtime.http.putWithMsg<void>(
    `${Api.roleAuthCancelAll}?roleId=${roleId}&userIds=${userIds.join(',')}`,
  );
}

/**
 * 批量授权用户
 * @param roleId 角色ID
 * @param userIds 用户ID集合
 * @returns void
 */
export function roleSelectAll(roleId: ID, userIds: IDS) {
  return runtime.http.putWithMsg<void>(
    `${Api.roleAuthSelectAll}?roleId=${roleId}&userIds=${userIds.join(',')}`,
  );
}

/**
 * 返回对应角色在指定域的授权树与勾选集合（授权视图：本域全量目录，配角色不需要菜单管理权限）
 * @param roleId 角色id
 * @param domain 菜单所属域（admin/biz）
 * @returns resp
 */
export function roleMenuTreeSelect(roleId: ID, domain: MenuDomain) {
  return runtime.http.get<MenuResp>(`${Api.root}/${roleId}/menu-tree`, {
    params: { domain },
  });
}

/**
 * 根据角色id获取部门树
 * @param roleId 角色id
 * @returns DeptResp
 */
export function roleDeptTree(roleId: ID) {
  return runtime.http.get<DeptResp>(`${Api.roleDeptTree}/${roleId}`);
}
