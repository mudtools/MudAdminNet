/** 业务应用可见范围：All 的 scopeId 固定为 0 */
export interface BusinessAppScope {
  scopeType: string;
  scopeId: number;
}

/** 业务应用入口（我的应用返回） */
export interface BusinessAppEntry {
  menuId: number;
  menuName?: string;
  path?: string;
  component?: string;
  mobile: boolean;
}

/** 业务应用 */
export interface BusinessApp {
  id?: number | string;
  code?: string;
  name?: string;
  ownerUserId?: number | string;
  /** draft / published / offline */
  status?: string;
  description?: string;
  createTime?: string;
  updateTime?: string;
  version?: number;
  menuIds?: number[];
  scopes?: BusinessAppScope[];
  canEnter?: boolean;
  entry?: BusinessAppEntry;
}
