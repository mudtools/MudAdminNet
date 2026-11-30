import type { ID, PageResult } from '@/api/common';

import type {
  AiMcpServer,
  AiMcpServerDeletePayload,
  AiMcpServerListQuery,
  AiMcpServerPayload,
  AiMcpServerProbePayload,
  AiMcpServerProbeResult,
} from './model';

import { runtime } from '@/runtime';

enum Api {
  list = '/ai/mcp-server/list',
  probe = '/ai/mcp-server/probe',
  root = '/ai/mcp-server',
}

/** 后端初始化与工具列表各有一段最长 30 秒的网络等待，前端需留出完整探测窗口。 */
const PROBE_TIMEOUT = 65_000;

export function aiMcpServerList(params?: AiMcpServerListQuery) {
  return runtime.http.get<PageResult<AiMcpServer>>(Api.list, { params });
}

export function aiMcpServerInfo(id: ID) {
  return runtime.http.get<AiMcpServer>(`${Api.root}/${id}`);
}

export function aiMcpServerAdd(data: AiMcpServerPayload) {
  return runtime.http.postWithMsg<void>(Api.root, data);
}

export function aiMcpServerUpdate(data: AiMcpServerPayload) {
  return runtime.http.putWithMsg<void>(Api.root, data);
}

export function aiMcpServerRemove(data: AiMcpServerDeletePayload) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${data.ids.join(',')}`, {
    versions: data.versions,
  });
}

export function aiMcpServerProbe(data: AiMcpServerProbePayload) {
  return runtime.http.post<AiMcpServerProbeResult>(Api.probe, data, {
    timeout: PROBE_TIMEOUT,
  });
}
