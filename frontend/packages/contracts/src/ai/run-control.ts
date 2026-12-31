/**
 * AI 交互对话运行态控制契约（停止 / 追加 / 查询）的常量、守卫与请求体。
 *
 * 与后端对应关系：`AiChatRunStatuses` / `AiChatRunStopModes` / `AiChatRunErrorCodes`
 * 同名同值；状态帧结构仍在 `./index.js` 中声明并引用本文件类型。
 *
 * 本文件只含常量、纯函数与类型，禁止引入任何运行时依赖。
 */

/**
 * 交互运行生命周期状态（与后端 `AiChatRunStatuses` 同名同值）：
 * running → stopping → stopped；正常完成 completed，失败 failed。
 */
export const AI_CHAT_RUN_STATUSES = [
  'running',
  'stopping',
  'stopped',
  'completed',
  'failed',
] as const;

export type AiChatRunStatus = (typeof AI_CHAT_RUN_STATUSES)[number];

/** 分级停止模式：graceful 等安全边界收口；immediate 立即中断在途调用。 */
export const AI_CHAT_RUN_STOP_MODES = ['graceful', 'immediate'] as const;

export type AiChatRunStopMode = (typeof AI_CHAT_RUN_STOP_MODES)[number];

/** 交互运行控制错误码（闭合集合，与前端提示分流共用）。 */
export const AI_CHAT_RUN_ERROR_CODES = [
  'none',
  'not_found',
  'run_not_active',
  'conflict',
  'invalid_mode',
  'invalid_input',
  'input_rejected',
] as const;

export type AiChatRunErrorCode = (typeof AI_CHAT_RUN_ERROR_CODES)[number];

export function isAiChatRunErrorCode(
  value: null | string | undefined,
): value is AiChatRunErrorCode {
  return AI_CHAT_RUN_ERROR_CODES.includes(value as AiChatRunErrorCode);
}

/** 分级停止请求体；空白由服务端归一化为 graceful。 */
export interface AiChatRunStopRequest {
  mode?: null | string;
}

/** 追加输入请求体：去空白非空、单条字节受限；仅运行中可追加。 */
export interface AiChatRunAppendRequest {
  content: string;
}

/** 运行控制回执：applied=false 时 errorCode 说明原因，status 为当前镜像状态。 */
export interface AiChatRunControlAck {
  applied: boolean;
  status: string;
  errorCode?: null | string;
}
