/**
 * AI 自动任务（业务化任务定义）契约（三端唯一类型来源）。
 *
 * 与后端对应关系：
 * - `AiAutoTaskBo/AiAutoTask/AiAutoTaskOptions/AiAutoTaskSchedulePreview` →
 *   `MudAdmin.Api.Contracts.AI.AiAutoTaskContracts`
 * - 所有雪花 ID 对外均为字符串（`jobId/agentId/recipientUserIds/userId/ownerUserId`），
 *   前端不序列化或反序列化 `jobParams`，结构化请求由后端换算。
 *
 * 该文件禁止引入任何运行时依赖：只用 type/interface。
 */

/** 执行计划类型：每天 / 每周 / 每月 / 自定义 Cron / 仅手动 */
export type AiAutoTaskScheduleKind =
  'custom' | 'daily' | 'manual' | 'monthly' | 'weekly';

/** 执行计划结构（请求提交与列表回显共用） */
export interface AiAutoTaskSchedule {
  kind: AiAutoTaskScheduleKind | string;
  /** HH:mm（每天 / 每周 / 每月使用） */
  time?: null | string;
  /** 1~7（周一=1；仅每周使用） */
  weekDay?: null | number;
  /** 1~31（仅每月使用） */
  dayOfMonth?: null | number;
  /** 自定义 Cron 表达式（仅自定义使用） */
  customCron?: null | string;
}

/** 创建/编辑请求体（执行器由后端固定为 aiAgentRun；paused=false 为保存并启用） */
export interface AiAutoTaskBo {
  jobName?: null | string;
  description?: null | string;
  /** 智能体主键（字符串雪花 ID） */
  agentId?: null | string;
  taskPrompt?: null | string;
  runIdentity?: null | string;
  maxTurns?: null | number;
  budgetTokens?: null | number;
  timeoutSeconds?: null | number;
  writeToolWhitelist?: null | string[];
  recipientUserIds?: null | string[];
  retryOnFailure?: boolean | null;
  schedule?: AiAutoTaskSchedule | null;
  paused: boolean;
}

/** 任务最近一次运行摘要（列表「最近结果」列） */
export interface AiAutoTaskLastRun {
  id: string;
  status: string;
  resultSummary?: null | string;
  errorCode?: null | string;
  finishedAt?: null | string;
  createTime?: null | string;
  deliveryStatus: string;
}

/** 任务定义视图（列表行与编辑回填共用） */
export interface AiAutoTask {
  jobId: string;
  jobName: string;
  description?: null | string;
  agentId?: null | string;
  agentName?: null | string;
  agentAvailable: boolean;
  taskPrompt?: null | string;
  runIdentity: string;
  maxTurns?: null | number;
  budgetTokens?: null | number;
  timeoutSeconds?: null | number;
  writeToolWhitelist: string[];
  recipientUserIds: string[];
  retryOnFailure: boolean;
  triggerType: string;
  cronExpression?: null | string;
  intervalSeconds?: null | number;
  schedule: AiAutoTaskSchedule;
  paused: boolean;
  scheduled: boolean;
  syncState?: null | string;
  triggerState?: null | string;
  nextFireTime?: null | string;
  manageable: boolean;
  ownerUserId: string;
  lastRun?: AiAutoTaskLastRun | null;
  createTime?: null | string;
  updateTime?: null | string;
}

/** 已发布且管理端可见的智能体候选 */
export interface AiAutoTaskAgentOption {
  id: string;
  name: string;
  description?: null | string;
  icon?: null | string;
}

/** 可写入白名单的工具候选 */
export interface AiAutoTaskToolOption {
  toolKey: string;
  name: string;
  displayName: string;
  description: string;
}

/** 表单约束与默认值（后端单一来源，前端不硬编码上下限） */
export interface AiAutoTaskLimits {
  taskPromptMaxChars: number;
  jobNameMaxChars: number;
  descriptionMaxChars: number;
  maxWriteToolWhitelist: number;
  maxRecipientUserIds: number;
  maxTurnsMin: number;
  maxTurnsMax: number;
  timeoutSecondsMin: number;
  timeoutSecondsMax: number;
  maxTurnsDefault: number;
  timeoutSecondsDefault: number;
}

/** 当前用户（接收人默认项） */
export interface AiAutoTaskCurrentUser {
  id: string;
  name: string;
}

/** 表单与筛选元数据（GET /ai/auto-task/options） */
export interface AiAutoTaskOptions {
  automationEnabled: boolean;
  limits: AiAutoTaskLimits;
  currentUser?: AiAutoTaskCurrentUser | null;
  agents: AiAutoTaskAgentOption[];
  writeTools: AiAutoTaskToolOption[];
}

/** 接收人检索项（仅启用用户，最小字段） */
export interface AiAutoTaskRecipientOption {
  userId: string;
  nickName: string;
  userName: string;
}

/** 执行计划换算与未来触发预览（非法输入 valid=false 且 error 为中文原因） */
export interface AiAutoTaskSchedulePreview {
  triggerType: string;
  cronExpression?: null | string;
  valid: boolean;
  error?: null | string;
  nextFireTimes: string[];
}
