import type { ServerInfo } from './model';

import { runtime } from '@/runtime';

/**
 * 服务节点运行信息（运行时/进程/CPU/磁盘/依赖健康）
 */
export function serverInfo() {
  return runtime.http.get<ServerInfo>('/monitor/server/info');
}
