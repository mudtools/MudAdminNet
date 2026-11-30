import type { DemoDataResult, ModuleSeed, ModuleSeedSyncResult } from './model';

import { runtime } from '@/runtime';

enum Api {
  demoData = '/system/module-seed/demo-data',
  list = '/system/module-seed/list',
  sync = '/system/module-seed/sync',
}

/**
 * 模块种子登记列表
 */
export function moduleSeedList() {
  return runtime.http.get<ModuleSeed[]>(Api.list);
}

/**
 * 同步核心与已启用模块的种子数据（只补缺）
 */
export function moduleSeedSync() {
  return runtime.http.postWithMsg<ModuleSeedSyncResult>(Api.sync);
}

/**
 * 导入演示数据（部门/岗位/演示角色与账号/示例菜单/示例流程/示例单据规则；幂等）
 */
export function demoDataImport() {
  return runtime.http.postWithMsg<DemoDataResult>(Api.demoData);
}
