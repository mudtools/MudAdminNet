export type ConnectorCredentialType =
  'API_KEY' | 'BASIC' | 'BEARER' | 'HMAC' | 'NONE';

export interface FlowConnector {
  /** 雪花 id 由后端序列化为字符串，避免 JS 精度丢失 */
  id: string;
  code: string;
  name: string;
  baseUrl: string;
  method: 'GET' | 'PATCH' | 'POST' | 'PUT' | string;
  headers?: string;
  timeoutMs: number;
  retryCount: number;
  credentialType: ConnectorCredentialType | string;
  hasCredentialSecret?: boolean;
  /** 编辑时留空表示保持原值（仅提交阶段使用） */
  credentialSecret?: string;
  signature?: string;
  enabled: number;
  remark?: string;
  createTime?: string;
}

/** 连接器下拉选项（设计器自动化动作引用） */
export interface FlowConnectorOption {
  code: string;
  name: string;
  method: string;
  baseUrl: string;
}

export interface FlowConnectorTestResult {
  success: boolean;
  statusCode?: number;
  body?: string;
  message?: string;
}
