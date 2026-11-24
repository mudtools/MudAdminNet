/** 委托范围类型（ALL=全部流程 / CATEGORY=指定分类 / DEFINITION=指定流程） */
export type DelegateScopeType = 'ALL' | 'CATEGORY' | 'DEFINITION';

/** 委托代理视图对象（长整型 id 由后端序列化为字符串） */
export interface FlowDelegate {
  id: string;
  delegatorId: string;
  delegatorName?: string;
  delegateId: string;
  delegateName?: string;
  scopeType: DelegateScopeType | string;
  scopeId?: null | string;
  scopeName?: string;
  /** UTC 时刻（带偏移） */
  startAt: string;
  /** UTC 时刻（带偏移，开区间） */
  endAt: string;
  enabled: number;
  /** 当前是否处于生效窗口且已启用 */
  active: boolean;
  remark?: string;
  createTime?: string;
}

/** 委托代理提交对象（新增/修改） */
export interface FlowDelegateForm {
  id?: string;
  delegatorId?: string;
  delegateId?: string;
  scopeType?: string;
  scopeId?: null | string;
  startAt?: string;
  endAt?: string;
  enabled?: number;
  remark?: string;
}
