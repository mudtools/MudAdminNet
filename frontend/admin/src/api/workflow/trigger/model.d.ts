export type FlowTriggerSourceType = 'EVENT' | 'TIMER' | 'WEBHOOK';

export interface FlowTrigger {
  /** 雪花 id 由后端序列化为字符串，避免 JS 精度丢失 */
  id: string;
  code: string;
  name: string;
  sourceType: FlowTriggerSourceType | string;
  eventKey?: string;
  filter?: string;
  definitionId?: string;
  flowCode?: string;
  flowName?: string;
  versionPolicy: 'fixed' | 'latest' | string;
  definitionVersion?: string;
  inputMapping?: string;
  dedupeKey?: string;
  hasWebhookSecret?: boolean;
  /** 编辑时留空表示保持原值（仅提交阶段使用） */
  webhookSecret?: string;
  timerCron?: string;
  timerTimezone?: string;
  nextFireAt?: string;
  enabled: number;
  remark?: string;
  createTime?: string;
}

export interface FlowTriggerRecord {
  id: string;
  triggerId: string;
  sourceType: string;
  dedupeKey: string;
  status: 'FAILED' | 'IGNORED' | 'PENDING' | 'SUCCESS' | string;
  instanceId?: string;
  error?: string;
  retryCount: number;
  nextRetryAt?: string;
  payload?: string;
  createTime: string;
}
