import type { ID, IDS, PageQuery, PageResult } from '@/api/common';

import type { BusinessApp, BusinessAppScope } from './model';

import { alovaInstance } from '@/utils/http';

enum Api {
  root = '/system/business-app',
}

/**
 * 分页查询业务应用（管理端）
 * @param params 查询参数
 */
export function businessAppList(params?: PageQuery) {
  return alovaInstance.get<PageResult<BusinessApp>>(Api.root, { params });
}

/**
 * 业务应用详情（含可见范围与关联菜单）
 * @param id 应用 id
 */
export function businessAppInfo(id: ID) {
  return alovaInstance.get<BusinessApp>(`${Api.root}/${id}`);
}

/** 当前用户可见且可进入的业务应用 */
export function myBusinessApps() {
  return alovaInstance.get<BusinessApp[]>(`${Api.root}/my`);
}

/**
 * 新增业务应用
 * @param data 应用参数
 */
export function businessAppAdd(data: Partial<BusinessApp>) {
  return alovaInstance.postWithMsg<void>(Api.root, data);
}

/**
 * 修改业务应用
 * @param data 应用参数（必须带 version）
 */
export function businessAppUpdate(data: Partial<BusinessApp>) {
  return alovaInstance.putWithMsg<void>(`${Api.root}/${data.id}`, data);
}

/**
 * 替换业务应用菜单归属（完整目标集合）
 * @param data 应用 id、菜单集合与版本
 */
export function businessAppUpdateMenus(data: {
  id: ID;
  menuIds: ID[];
  version?: number;
}) {
  return alovaInstance.putWithMsg<void>(`${Api.root}/${data.id}/menus`, {
    menuIds: data.menuIds,
    version: data.version,
  });
}

/**
 * 发布业务应用
 * @param data 应用 id 与版本
 */
export function businessAppPublish(data: { id: ID; version?: number }) {
  return alovaInstance.postWithMsg<void>(`${Api.root}/${data.id}/publish`, {
    version: data.version,
  });
}

/**
 * 下架业务应用
 * @param data 应用 id 与版本
 */
export function businessAppOffline(data: { id: ID; version?: number }) {
  return alovaInstance.postWithMsg<void>(`${Api.root}/${data.id}/offline`, {
    version: data.version,
  });
}

/**
 * 删除业务应用（仅未发布且无关联菜单的草稿）
 * @param ids 应用 id 集合
 */
export function businessAppRemove(ids: IDS) {
  return alovaInstance.deleteWithMsg<void>(`${Api.root}/${ids}`);
}

/** 可见范围类型常量 */
export const ScopeTypes = {
  All: 'All',
  Role: 'Role',
  Dept: 'Dept',
  User: 'User',
} as const;

export type ScopeType = (typeof ScopeTypes)[keyof typeof ScopeTypes];

/**
 * 构造可见范围（All 固定 scopeId 0）
 * @param scopes 编辑态范围
 */
export function normalizeScope(scopes: BusinessAppScope[]): BusinessAppScope[] {
  return scopes.map((scope) =>
    scope.scopeType === ScopeTypes.All
      ? { scopeId: 0, scopeType: ScopeTypes.All }
      : scope,
  );
}
