import type { ModuleSeed, ModuleSeedSyncResult } from './model';

import { runtime } from '@/runtime';

enum Api {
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
