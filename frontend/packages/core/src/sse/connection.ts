import type { SseEvent } from './parse';

import { BusinessException, UnauthorizedException } from '@mud/contracts/http';

import { parseSseFrames } from './parse';

export interface SseConnectionOptions {
  /** 连接地址（见 buildSseUrl） */
  url: string;
  /** 额外请求头（含 Authorization） */
  headers?: Record<string, string>;
  /**
   * 每次建连 / 重连前解析请求头。
   *
   * 令牌会被静默续期：连接建立时抓一份静态头，休眠唤醒或退避重连后就会带着过期令牌被 401 拒掉，
   * 而连接一旦因 401 停止重试，推送就再也回不来。这里把「取令牌」延迟到每次实际请求之前。
   */
  resolveHeaders?: () => Promise<Record<string, string> | undefined>;
  /** 每收到一条完整事件回调一次 */
  onEvent: (event: SseEvent) => void;
  /** 每次连接建立成功（含自动重连） */
  onOpen?: () => void;
  /** 连接/读取失败（会自动重试；调用方只需记录） */
  onError?: (error: unknown) => void;
  /** 首次重连间隔，默认 1s */
  initialDelayMs?: number;
  /** 退避上限，默认 30s */
  maxDelayMs?: number;
  /** 测试注入：替代全局 fetch */
  fetchImpl?: typeof fetch;
  /** 测试注入：替代 setTimeout 退避 */
  sleepImpl?: (ms: number) => Promise<void>;
}

export interface SseConnection {
  /** 主动关闭（abort 底层请求并停止重连），幂等 */
  close: () => void;
  /** 是否已关闭 */
  readonly closed: boolean;
}

/** 从 `R` 错误体中保留稳定错误码；非 JSON 返回 null */
function readBusinessError(
  raw: string,
  fallback: string,
): BusinessException | null {
  const text = raw?.trim();
  if (!text || !text.startsWith('{')) {
    return null;
  }

  try {
    const value = JSON.parse(text) as {
      code?: number;
      errorCode?: string;
      message?: string;
      msg?: string;
    };
    if (typeof value?.code !== 'number') {
      return null;
    }
    return new BusinessException(
      value.code,
      value.msg ?? value.message ?? fallback,
      value.errorCode,
    );
  } catch {
    return null;
  }
}

/**
 * 基于 `fetch` + `ReadableStream` 的 SSE 客户端。
 *
 * 为什么不用原生 `EventSource`：EventSource 无法设置请求头，访问令牌只能拼进 URL
 * （落进 nginx access log / APM 采样）。改用流式 fetch 后令牌走 `Authorization` 头，
 * 服务端零改动即可复用既有认证管道（`ExtractToken` 已支持 header）。
 *
 * 重连策略：指数退避 1s→2s→4s→…→30s 上限，无限重试（连接成功即重置）；
 * 401/403 视为凭证失效，停止重试交由令牌联动重建连接（避免无意义刷接口）；
 * HTTP 200 但非事件流（推送关闭 / clientid 校验失败 / 连接限流等业务错误体）不算连接成功：
 * 普通业务错误只告警一次，按退避继续重试（限流窗口过去或配置恢复后自愈）；
 * 错误体中的 401/403 与 HTTP 401/403 一致，停止重试并交由会话联动处理。
 */
export function createSseConnection(
  options: SseConnectionOptions,
): SseConnection {
  const {
    url,
    headers = {},
    onEvent,
    onOpen,
    onError,
    initialDelayMs = 1000,
    maxDelayMs = 30_000,
  } = options;
  const doFetch = options.fetchImpl ?? globalThis.fetch;
  const controller = new AbortController();
  /** 等待退避时可在 close 时立刻唤醒，避免定时器继续存活 */
  let cancelSleep: (() => void) | null = null;
  const sleep = (ms: number): Promise<void> => {
    if (options.sleepImpl) {
      const sleepImpl = options.sleepImpl;
      return new Promise<void>((resolve) => {
        let settled = false;
        const done = () => {
          if (settled) {
            return;
          }
          settled = true;
          cancelSleep = null;
          resolve();
        };
        cancelSleep = done;
        void sleepImpl(ms).then(done, done);
      });
    }
    return new Promise<void>((resolve) => {
      const timer = setTimeout(() => {
        cancelSleep = null;
        resolve();
      }, ms);
      cancelSleep = () => {
        clearTimeout(timer);
        cancelSleep = null;
        resolve();
      };
    });
  };

  /** 退避重连前重建请求头：令牌可能刚被静默续期，静态头会让重连必 401 */
  const resolveHeaders = () => {
    const resolver = options.resolveHeaders;
    if (!resolver) {
      return Promise.resolve(headers);
    }
    return Promise.resolve()
      .then(() => resolver())
      .then((resolved) => resolved ?? headers)
      .catch(() => headers);
  };

  let closed = false;
  let delay = initialDelayMs;
  /** 本次连接是否真的收到过数据（含心跳注释帧）：只有"拿到数据"才算连接成功，退避才重置 */
  let receivedAny = false;
  /** 非事件流响应只告警一次（推送关闭时避免每次退避重试都刷控制台） */
  let warnedNonStream = false;

  const consume = async (body: ReadableStream<Uint8Array>) => {
    const reader = body.getReader();
    const decoder = new TextDecoder();
    let buffer = '';

    try {
      for (;;) {
        const { done, value } = await reader.read();
        if (done) {
          return;
        }
        if (!value) {
          continue;
        }
        // 收到任意字节（含仅心跳注释帧）即视为连接存活，避免长连接断开后退避持续放大
        receivedAny = true;

        buffer += decoder.decode(value, { stream: true });
        const { events, rest } = parseSseFrames(buffer);
        buffer = rest;
        for (const event of events) {
          onEvent(event);
        }
      }
    } finally {
      try {
        reader.releaseLock();
      } catch {
        // 流已 cancel：忽略
      }
    }
  };

  const run = async () => {
    let attempt = 0;
    while (!closed) {
      receivedAny = false;
      try {
        // 首帧用静态头同步发起（不额外让出一帧）；退避重连前重新取令牌，
        // 否则休眠唤醒后带着过期令牌重连，会被 401 永久停连。
        const requestHeaders = attempt === 0 ? headers : await resolveHeaders();
        attempt += 1;
        if (closed) {
          return;
        }

        const response = await doFetch(url, {
          cache: 'no-store',
          headers: { Accept: 'text/event-stream', ...requestHeaders },
          signal: controller.signal,
        });

        if (response.status === 401 || response.status === 403) {
          const fallback = `SSE 鉴权失败：HTTP ${response.status}`;
          const businessError = readBusinessError(
            await response.text().catch(() => ''),
            fallback,
          );
          if (response.status === 401) {
            onError?.(
              new UnauthorizedException(businessError?.message ?? fallback),
            );
          } else {
            onError?.(
              new BusinessException(
                403,
                businessError?.message ?? fallback,
                businessError?.errorCode,
              ),
            );
          }
          return;
        }

        if (!response.ok || !response.body) {
          const fallback = `SSE 连接失败：HTTP ${response.status}`;
          const businessError = readBusinessError(
            await response.text().catch(() => ''),
            fallback,
          );
          throw businessError ?? new Error(fallback);
        }

        // 业务异常走 HTTP 200 + `R` 错误体（推送未启用 / clientid 校验失败 / 建连限流等）：
        // 不是事件流就不能当“连接成功”；普通错误只告警一次，鉴权错误直接停止重连。
        const contentType = response.headers?.get?.('content-type') ?? '';
        if (contentType && !contentType.includes('text/event-stream')) {
          if (!warnedNonStream) {
            warnedNonStream = true;
            const fallback = `SSE 端点返回非事件流响应：HTTP ${response.status}`;
            const body = await response.text().catch(() => '');
            const businessError = readBusinessError(body, fallback);
            if (businessError?.code === 401) {
              onError?.(new UnauthorizedException(businessError.message));
              return;
            }
            if (businessError?.code === 403) {
              onError?.(businessError);
              return;
            }
            onError?.(businessError ?? new Error(fallback));
          }
        } else {
          warnedNonStream = false;
          onOpen?.();
          await consume(response.body);
        }
      } catch (error) {
        if (closed) {
          return;
        }
        onError?.(error);
      }

      if (closed) {
        return;
      }

      // 收到过数据说明连接确实可用：退避回到起点；否则持续放大，避免服务端秒断时刷请求
      if (receivedAny) {
        delay = initialDelayMs;
      }
      await sleep(delay);
      delay = Math.min(delay * 2, maxDelayMs);
    }
  };

  void run().catch(() => {
    // run 内部已逐轮捕获；此处兜底防止 onError 自身抛错形成未处理拒绝
  });

  return {
    close() {
      closed = true;
      cancelSleep?.();
      controller.abort();
    },
    get closed() {
      return closed;
    },
  };
}
