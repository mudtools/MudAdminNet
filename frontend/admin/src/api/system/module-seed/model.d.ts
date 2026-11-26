/** 模块种子登记 */
export interface ModuleSeed {
  moduleName: string;
  seedVersion: string;
  appliedAt: string;
  menuCount: number;
  dictTypeCount: number;
  dictDataCount: number;
  configCount: number;
}

/** 单模块同步结果 */
export interface ModuleSeedSyncModule {
  moduleName: string;
  seedVersion: string;
  menus: number;
  dictTypes: number;
  dictData: number;
  configs: number;
  message?: null | string;
  applied: boolean;
}

/** 模块种子同步结果 */
export interface ModuleSeedSyncResult {
  seedVersion: string;
  trigger: string;
  modules: ModuleSeedSyncModule[];
  menuInserted: number;
  menuUpdated: number;
  dictTypeInserted: number;
  dictDataInserted: number;
  configInserted: number;
  roleMenuInserted: number;
  warnings: string[];
  errors: string[];
  disabledModules: string[];
  elapsedMs: number;
}
