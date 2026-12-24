/**
 * Push 式运行契约（三端唯一类型来源）。
 *
 * 与后端对应关系：
 * - 状态 / 停止模式 / 错误码常量与 `MudAdmin.Api.Contracts.Ai.AiPushTurnStatuses`
 *   等同名同值；
 * - 请求 / 结果 / 状态 DTO → `AiPushTurnContracts`。
 *
 * 该文件禁止引入任何运行时依赖：只用 type/interface 与常量。
 */

/**
 * 雪花 ID 兼容字符串。保持内联联合而不是引用 `./index.js`：
 * 分文件后交叉引用会让 `@mud/contracts/ai` 子路径产生产物耦合。
 */
export type AiPushTurnId = number | string;

/** 运行态生命周期状态：idle → planning → active → stopping → idle。 */
export type AiPushTurnStatus = 'active' | 'idle' | 'planning' | 'stopping';

/** 分级停止模式：graceful 停在安全边界并保留部分产物；immediate 尽快中断在途调用。 */
export type AiPushStopMode = 'graceful' | 'immediate';

/** 信号错误码（闭合集合，维度与前端提示共用）。 */
export type AiPushErrorCode =
  | 'conflict'
  | 'invalid_mode'
  | 'none'
  | 'not_found'
  | 'not_running'
  | 'timeout';

/** 运行中纠偏请求体：用户在 Agent 推进过程中追加的指令。 */
export interface AiPushPreemptRequest {
  message: string;
}

/** 分级停止请求体；空白由服务端归一化为 graceful。 */
export interface AiPushStopRequest {
  mode?: null | string;
}

/** 信号下发结果：applied=false 时 errorCode 说明原因，status 为当前权威状态。 */
export interface AiPushTurnSignalResult {
  applied: boolean;
  status: string;
  errorCode?: null | string;
}

/** 运行态查询结果（状态帧与断线重连重渲染用）。 */
export interface AiPushTurnStateDto {
  runId: AiPushTurnId;
  sessionId: string;
  turnNo: number;
  status: AiPushTurnStatus | string;
  preemptPayloadJson?: null | string;
  stopMode?: null | string;
  updatedAt?: null | string;
}

/** 可接受运行中信号的状态集合（planning / active）。 */
export const AI_PUSH_SIGNAL_ACCEPTED_STATUSES = ['planning', 'active'] as const;

/** 全部合法停止模式（校验与归一化共用）。 */
export const AI_PUSH_STOP_MODES = ['graceful', 'immediate'] as const;
