/** SSE 端点默认路径（与后端 `[Route("resource/message")]` 一致） */
export const SSE_PATH = '/resource/message';

export interface SseUrlInput {
  /** 后端基地址（可为相对路径，如 `/dev-api`） */
  apiURL?: string;
  /** 客户端标识（非敏感，走 Query；后端 clientid 校验读 header 或 query） */
  clientId?: string;
  /** 连接标识（前端每标签页生成一次，重连复用） */
  connectionId?: string;
  /** 覆盖默认端点路径（测试/多端点场景） */
  path?: string;
}

/**
 * 构造 SSE 连接地址。
 *
 * 注意：访问令牌**不**进 URL（改走 `Authorization` 请求头），
 * 因此本函数不接收 token，避免凭证再次落进反代/APM 访问日志。
 */
export function buildSseUrl(input: SseUrlInput): string {
  const base = (input.apiURL ?? '').replace(/\/+$/, '');
  const path = input.path ?? SSE_PATH;
  const params = new URLSearchParams();

  if (input.clientId) {
    params.set('clientid', input.clientId);
  }

  if (input.connectionId) {
    params.set('connectionId', input.connectionId);
  }

  const query = params.toString();
  return query ? `${base}${path}?${query}` : `${base}${path}`;
}

export function createConnectionId(): string {
  const cryptoObj = globalThis.crypto;
  if (cryptoObj && typeof cryptoObj.randomUUID === 'function') {
    return cryptoObj.randomUUID();
  }
  return `c-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
}
