export interface OrgSyncSourceVo {
  // 主键是雪花 ID，后端按字符串下发，禁止声明为 number（> 2^53 会丢精度）
  id: ID;
  source: string;
  keyName: string;
  displayName: string;
  enabled: boolean;
  syncDepts: boolean;
  syncUsers: boolean;
  scopeConfig: null | string;
  createTime?: string;
  updateTime?: string;
}

/** 同步源表单：凭据只在新增或显式填写时提交 */
export interface OrgSyncSourceForm {
  id?: ID;
  source: string;
  keyName: string;
  displayName: string;
  appId: string;
  appSecret?: string;
  enabled: boolean;
  syncDepts: boolean;
  syncUsers: boolean;
  scopeConfig?: string;
}

export interface OrgSyncRunVo {
  id: ID;
  sourceId: ID;
  triggerType: string;
  dryRun: boolean;
  status: string;
  startedAt?: string;
  finishedAt?: string;
  totalCountsJson: null | string;
  resultCountsJson: null | string;
  errorMessage: null | string;
}

export interface OrgSyncItemLogVo {
  id: ID;
  runId: ID;
  phase: string;
  action: string;
  objectKey: string;
  subjectId?: ID;
  subjectName: null | string;
  message: string;
  result: string;
}

/** 试运行/实跑结果摘要 */
export interface OrgSyncRunResult {
  runId?: ID;
  dryRun: boolean;
  counts: Record<string, number>;
  warnings: string[];
}
