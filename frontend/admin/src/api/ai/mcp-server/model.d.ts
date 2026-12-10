import type { PageQuery } from '@/api/common';

export type AiMcpServerStatus = '0' | '1';

/** MCP 服务读模型；后端只返回请求头/环境变量名称，绝不返回明文。 */
export interface AiMcpServer {
  id: string;
  name: string;
  endpoint: string;
  /** auto / streamable_http / sse / stdio */
  transportType?: string;
  command?: null | string;
  arguments?: string[];
  environmentNames?: string[];
  description?: null | string;
  status: AiMcpServerStatus;
  headerNames: string[];
  /** 勾选的外部工具名（空 = 全量暴露） */
  enabledTools?: null | string[];
  version?: null | number;
  createTime?: string;
  updateTime?: string;
}

export interface AiMcpServerListQuery extends PageQuery {
  name?: string;
  status?: AiMcpServerStatus;
}

/**
 * MCP 服务写模型。
 * 编辑时 headers 为 null 且 clearHeaders 为 false 表示保持原值；
 * headers 非空表示整体替换请求头；clearHeaders 为 true 表示清空。
 */
export interface AiMcpServerPayload {
  id?: string;
  name?: string;
  endpoint?: string;
  /** auto / streamable_http / sse / stdio；null = 不改 */
  transportType?: null | string;
  /** stdio 启动命令（null = 不改） */
  command?: null | string;
  /** stdio 启动参数（null = 不改） */
  arguments?: null | string[];
  /** stdio 环境变量（null = 不改，空对象 = 清空） */
  environment?: null | Record<string, string>;
  headers?: null | Record<string, string>;
  clearHeaders?: boolean;
  description?: null | string;
  status?: AiMcpServerStatus;
  /** 勾选的工具名；null = 不改，空数组 = 全量暴露 */
  enabledTools?: null | string[];
  version?: null | number;
}

/** 删除路径只传 ID，乐观锁版本必须按相同顺序放入请求体。 */
export interface AiMcpServerDeletePayload {
  ids: string[];
  versions: number[];
}

/** 探针不使用服务 ID，无法读取已保存的请求头明文。 */
export interface AiMcpServerProbePayload {
  endpoint: string;
  transportType?: null | string;
  command?: null | string;
  arguments?: null | string[];
  environment?: null | Record<string, string>;
  headers?: null | Record<string, string>;
}

export interface AiMcpServerProbeResult {
  connected: boolean;
  serverName?: null | string;
  serverVersion?: null | string;
  toolCount: number;
  /** 探测到的工具名清单；前端据此渲染勾选 */
  tools?: null | string[];
  errorMessage?: null | string;
}
