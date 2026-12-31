/**
 * AI 对话共享契约（三端唯一类型来源）。
 *
 * 与后端对应关系：
 * - `AiChatRequest/AiChatReply/AiChatStreamChunk` → `MudAdmin.Api.Contracts.AI`（/ai/chat、/ai/chat/stream）
 * - `AiRuntimeInfo/AiModelOption/AiAgentOption` → `IAiRuntimeInfoProvider`（/ai/config）
 * - `AiSession*` → `AiSessionController`（/ai/session/**）
 * - `AiAgentBasicConfig/AiAgentQuestionRecommend` → `AiAgentContracts`（智能体基础交互配置）
 *
 * 该文件禁止引入任何运行时依赖：只用 type/interface，供 admin / home / APP 三端与
 * `@mud/core/ai`、`@mud/ai/views` 共同引用。
 */

/**
 * 雪花 ID 在全局 JSON 管线中按字符串返回，同时兼容测试或旧端点中的数字。
 * 这里保持内联联合而不是 `ID` 别名：`packages/core` 的 `useAiChat` 返回类型会
 * 推导出该别名，若指向 `./common.js` 会触发 TS2883（声明产物不可移植）。
 */
export type AiChatId = number | string;

/** 聊天角色（与后端 AiChatMessage.Role 对齐；服务端历史唯一真相，客户端只能提交 user） */
export type AiChatRole = 'assistant' | 'user';

/**
 * 会话工作模式（与后端 AiChatModes 对齐）：
 * - `default`：默认行为；
 * - `plan`：先给计划再执行，计划变更要说明（仅提示词层约束，无额外调用）；
 * - `ask`：只依据资料回答，工具装配期硬过滤写类工具。
 */
export type AiChatMode = 'ask' | 'default' | 'plan';

/** 命中高亮区间（UTF-16 下标，[start, end)），相对 snippet；由后端计算并合并去重。 */
export interface AiHighlightRange {
  start: number;
  end: number;
}

/** 回答引用的知识片段；chunkId 是稳定去重键。 */
export interface AiChatCitation {
  knowledgeId: AiChatId;
  knowledgeName: string;
  documentId: AiChatId;
  /** 知识库文档业务编码（KBDOC）；旧数据可能缺失 */
  documentCode?: null | string;
  fileName: string;
  chunkId: AiChatId;
  chunkNo: number;
  snippet: string;
  /** 检索原始分数，不强制映射为百分比。 */
  score: number;
  /** 绝对字符区间起点；旧数据可能缺失按 0 处理 */
  startPosition?: number;
  /** 绝对字符区间终点（不含）；旧数据可能缺失按 0 处理 */
  endPosition?: number;
  /** 所属标题路径（面包屑）；旧数据可能缺失 */
  heading?: null | string;
  /** 页码（1 基）；非分页文档为 null */
  page?: null | number;
  /** 页内纵坐标（pt，左上原点 y 向下）；缺失时为 null，供 PDF 定位查看器画框 */
  top?: null | number;
  /** 页内横坐标（pt）；缺失时为 null */
  left?: null | number;
  /** 命中高亮区间（相对 snippet）；无命中或旧数据时为 null */
  highlightRanges?: AiHighlightRange[] | null;
}

/**
 * 引用审计摘要（与后端 `AiCitationAuditSummary` 同名字段）：
 * 仅计数与档位，绝不含正文/片段；前端据此渲染可信度角标。
 */
export interface AiCitationAuditSummary {
  total: number;
  verified: number;
  unverified: number;
  mode: string;
}

/** 智能体推荐追问配置。 */
export interface AiAgentQuestionRecommend {
  enabled: boolean;
  prompt?: null | string;
}

/** 智能体长期记忆开关（与部署级 Ai:Memory:Enabled 取 AND）。 */
export interface AiAgentMemoryConfig {
  enabled: boolean;
}

/** 智能体基础交互配置（与后端 `AiAgentBasicConfig` 字段一致）。 */
export interface AiAgentBasicConfig {
  backgroundImg?: null | string;
  /** 会话工作模式（缺省 default） */
  chatMode?: AiChatMode | null;
  commands?: null | string[];
  memory?: AiAgentMemoryConfig | null;
  openQuestions?: null | string[];
  openScript?: null | string;
  questionRecommend?: AiAgentQuestionRecommend | null;
}

/** 智能体治理配置（与后端 `AiAgentGovernanceConfig` 字段一致）。 */
export interface AiAgentGovernanceConfig {
  /** 是否允许用户在对话页切换模型；缺失视为允许。 */
  allowModelOverride: boolean;
}

/** 已发布智能体选项；至少包含内置系统助手。 */
export interface AiAgentOption {
  agentId: AiChatId;
  agentKey: string;
  name: string;
  description?: null | string;
  versionNo: number;
  modelKey: string;
  basic: AiAgentBasicConfig;
  isBuiltIn?: boolean;
  /** 发布快照治理配置：锁定时对话页禁用模型切换（快照缺失视为允许）。 */
  allowModelOverride?: boolean;
  /** 资产级图标（Iconify 名称，如 lucide:bot）；留空时前端回退统一机器人图标 */
  icon?: null | string;
  /** 绑定的知识库数量（发布快照不保存知识 ID，由关系表回填） */
  knowledgeCount?: number;
  /** 快照内的本地工具数量（skills.toolNames） */
  toolCount?: number;
  /** 绑定的 MCP 服务数量 */
  mcpServerCount?: number;
  /** 存在与已发布快照语义不一致的草稿（仅管理端提示，不代表助手端已生效） */
  hasUnpublishedDraft?: boolean;
}

/** 附件类型（与后端 AiAttachmentKind 对齐） */
export type AiAttachmentKind = 'image' | 'text';

/** 附件引用（只传 ossId 与展示元数据；服务端校验归属后读内容） */
export interface AiChatAttachment {
  kind: AiAttachmentKind;
  /** OSS 主键（雪花 ID，超过 JS 安全整数，沿用上传接口的字符串口径） */
  ossId: string;
  name?: null | string;
  mimeType?: null | string;
}

/** 聊天消息 */
export interface AiChatMessage {
  role: AiChatRole;
  content: string;
  /** 本轮附件（仅 user 消息有效；服务端只接受元数据） */
  attachments?: AiChatAttachment[] | null;
}

/**
 * 聊天请求（agentId 标识已发布智能体；会话按 Agent 与发布版本隔离）。
 * `knowledgeBaseId` 非空表示「知识库作用域会话」：检索范围恒为该单库，与 `agentId` 互斥。
 */
/** 采样参数快照（与后端 AiAgentModelParameters 一致；缺省字段表示未配置）。 */
export interface AiAgentModelParameters {
  temperature?: null | number;
  topP?: null | number;
  maxOutputTokens?: null | number;
  reasoningEffort?: null | string;
  reasoningOutput?: null | string;
}

/**
 * 本轮临时采样覆盖：仅作用于当轮、不落库，缺省字段沿用快照值。
 * 不受模型治理开关约束，属调试能力。
 */
export interface AiSamplingOverride {
  temperature?: null | number;
  topP?: null | number;
  maxOutputTokens?: null | number;
  reasoningEffort?: null | string;
}

export interface AiChatRequest {
  sessionId?: null | string;
  messages: AiChatMessage[];
  modelKey?: null | string;
  agentId?: AiChatId | null;
  knowledgeBaseId?: AiChatId | null;
  /** 本轮临时采样参数覆盖（仅当轮生效，不落库） */
  override?: AiSamplingOverride | null;
  /**
   * 草稿预览通道标识：非空即用该草稿版本配置试聊（不落会话/不记用量）。
   * long 按契约字符串化；为空表示走已发布智能体正常对话。
   */
  previewAgentVersionId?: null | string;
}

/** 非流式回复 */
export interface AiChatReply {
  sessionId: string;
  content: string;
  /** 上游模型名 */
  model: string;
  /** 实际服务的模型标识（降级后即被降级到的模型） */
  modelKey?: null | string;
  /** 非空表示主模型首字节前失败、已单层降级（值为原模型标识） */
  degradedFrom?: null | string;
  citations?: AiChatCitation[] | null;
  /** 思考内容（非流式；Ai:Reasoning:Enabled 且模型/智能体配置推理档位时返回） */
  reasoningContent?: null | string;
  /** 服务端生成的推荐追问（独立超时、不占配额） */
  recommendedQuestions?: null | string[];
  /** 本轮实际生效的采样参数快照（含覆盖后的终值，调试与回溯用） */
  effectiveParameters?: AiAgentModelParameters | null;
  /** 本轮助手消息 seq（供即时反馈定位；落库失败/零产出时缺省） */
  assistantSeq?: null | number;
  /** 本轮耗时毫秒（上游未返回时缺省） */
  durationMs?: null | number;
  /**
   * 本轮 Push 运行 ID（长任务/自动运行才有；普通请求-响应轮次为 null）。
   * 非空即表示该轮支持运行中 preempt / 分级 stop。
   */
  pushRunId?: AiChatId | null;
}

/** 提案业务种类（前端据此渲染对应确认卡片，确认端点据此分流权限与执行器）。 */
export type AiPendingActionKind =
  | 'approval'
  | 'document'
  | 'scheduling_add_job'
  | 'scheduling_pause'
  | 'scheduling_resume'
  | 'scheduling_trigger'
  | 'scheduling_update_job'
  | 'tool_approval'
  | 'user_fillup'
  | 'workflow_complete'
  | 'workflow_start';

/** 调度提案预览信息（trigger/target 与任务变更共用，按 action 取用对应字段）。 */
export interface AiSchedulingPreview {
  /** 任务展示名（触发/暂停/恢复） */
  taskDisplayName?: null | string;
  /** 计划触发时刻（UTC ISO 8601；触发提案为触发后的下一次） */
  nextFireTime?: null | string;
  /** 触发器状态（暂停/恢复） */
  triggerState?: null | string;
  /** 是否已排入计划（暂停/恢复） */
  scheduled?: boolean;
  /** 变更字段列表（新建/修改） */
  changedFields?: string[];
  /** 未来触发时刻（UTC ISO 8601；变更触发方式时给出） */
  nextFireTimes?: string[];
}

/** 自定义任务定义快照（CustomJobBo 的 camelCase 投影；提案载荷只携带必要字段）。 */
export interface AiSchedulingJobBody {
  /** 任务 ID（字符串，超 JS 安全整数；新建提案省略，修改提案在 details.jobId 中给出） */
  jobId?: null | string;
  jobName?: null | string;
  executorName?: null | string;
  triggerType?: null | string;
  cronExpression?: null | string;
  intervalSeconds?: null | number;
  jobParams?: null | string;
  maxRetryTimes?: null | number;
  retryInterval?: null | number;
  description?: null | string;
  /** 是否暂停；新建提案由服务端强制为 true */
  paused?: boolean;
}

/**
 * 调度提案卡片数据（detailsJson 反序列化后结构，与后端 SchedulingToolPayloads 对齐）：
 * - `trigger`：按执行器名或 JobKey + 分组手动触发一次；
 * - `pause` / `resume`：按 JobKey 暂停/恢复；
 * - `add_job` / `update_job`：新建（强制暂停态）/ 修改自定义任务。
 */
export interface AiSchedulingActionDetails {
  action: 'add_job' | 'pause' | 'resume' | 'trigger' | 'update_job';
  /** 执行器名（trigger/pause/resume 至少其一与 jobKey 同时给出） */
  executorName?: null | string;
  jobKey?: null | string;
  group?: null | string;
  /** 触发参数（JSON 字符串；触发提案） */
  jobParams?: null | string;
  /** 工作流上下文（JSON 字符串；触发工作流任务时可选） */
  wfContext?: null | string;
  /** 目标任务展示名（服务端解析后的稳定口径） */
  taskDisplayName?: null | string;
  /** 任务 ID（字符串，超 JS 安全整数；仅 update_job） */
  jobId?: null | string;
  /** 任务定义快照（add_job/update_job） */
  body?: AiSchedulingJobBody | null;
  preview?: AiSchedulingPreview | null;
}

/** 变量取值出处：模型必须从用户本轮原话中摘录片段，随卡片供核对。 */
export interface AiWorkflowVariableSource {
  field: string;
  quote: string;
}

/** 发起流程提案卡片数据（detailsJson 反序列化后结构）。 */
export interface AiWorkflowStartDetails {
  flowCode: string;
  flowName: string;
  variables: Record<string, unknown>;
  variableSources: AiWorkflowVariableSource[];
  sponsorName: string;
}

/** 待办审批提案卡片数据（detailsJson 反序列化后结构）。 */
export interface AiWorkflowCompleteDetails {
  flowName: string;
  businessTitle: string;
  /** 服务端映射后的跳转类型：PASS / REJECT */
  action: string;
  /** 展示文案：通过 / 退回 */
  actionLabel: string;
  comment?: null | string;
  targetNode?: null | string;
}

/** 待确认的 AI 工具动作（提议 + 确认）：模型只能提议，写入由用户点击后由服务端执行。 */
export interface AiPendingAction {
  /** 提案主键（确认/取消端点使用） */
  id: AiChatId;
  title: string;
  /** 生成格式：docx / xlsx；工作流提案不使用 */
  format: string;
  /** 展示摘要（由服务端生成） */
  summary: string;
  /** 提案业务种类；缺失时按 document 处理 */
  actionKind?: AiPendingActionKind | null;
  /** 卡片渲染数据（JSON 字符串）：流程名、字段值与出处对照、动作、意见等 */
  detailsJson?: null | string;
  /**
   * 所属编排运行 id（仅 graph 挂起帧携带）；交互链路的工具确认动作恒为 null。
   * 非空即表示该提案由编排挂起产生，确认/驳回必须走 `runs/{runId}/resume`。
   */
  runId?: AiChatId | null;
  /** 产生挂起的编排节点 id（graph 续跑定位用；config 模式恒 null） */
  nodeId?: null | string;
  /** 表单 schema JSON（`user_fillup` 挂起时下发；审批/工具提案恒 null） */
  formSchemaJson?: null | string;
  /** 必填字段名（`user_fillup` 校验用；审批/工具提案恒空） */
  requiredFields?: null | string[];
}

/** AI 提案确认结果（POST /ai/tool/action/{id}/confirm 返回体）。 */
export interface AiToolActionResult {
  success: boolean;
  message: string;
  /** 单据号或文档 ID（字符串；可能为空） */
  billCode?: null | string;
}

/** 流式增量（SSE data 负载） */
export interface AiChatStreamChunk {
  sessionId: string;
  delta: string;
  done: boolean;
  /** 实际服务的模型标识 */
  modelKey?: null | string;
  /** 非空表示已降级（值为原模型标识） */
  degradedFrom?: null | string;
  /** 一次性阶段帧：当前仅 context_reset（模型变更或超过活跃窗口，本轮不带历史） */
  phase?: null | string;
  /** 阶段帧的展示文案（如"上下文已重置"） */
  phaseText?: null | string;
  /** 编排节点 id（仅 graph 节点开始/完成/失败相位帧携带），供画布高亮定位 */
  nodeId?: null | string;
  /** 首帧携带本轮引用；后续帧可能补充，前端需按 chunkId 去重。 */
  citations?: AiChatCitation[] | null;
  /**
   * 引用审计摘要（仅 citations/终态相关帧携带）：与引用同口径下发，
   * 只含计数与档位、不含正文；warn 保留全部引用，strict 已剔除未核实引用。
   */
  audit?: AiCitationAuditSummary | null;
  agentId?: AiChatId | null;
  agentVersionId?: AiChatId | null;
  /** 本轮检索作用域：`agent` / `knowledge`（知识库作用域下 scopeId 为知识库 ID）。 */
  scopeKind?: null | string;
  scopeId?: AiChatId | null;
  /** 思考增量（仅 phase=reasoning 的帧有效；绝不混入 delta） */
  reasoningDelta?: null | string;
  /** 推荐追问（done 之前的 recommendations 帧一次性下发） */
  recommendations?: null | string[];
  /** 文档生成提案（propose_document 结果帧一次性下发；前端渲染确认卡片） */
  pendingAction?: AiPendingAction | null;
  /**
   * 子智能体调用信息（仅 phase=tool_result 帧携带）：供对话时间线展示
   * 「已调用子智能体 X（耗时/token）」；不含结果正文。
   */
  subAgent?: AiSubAgentCallInfo | null;
  /** 本轮实际生效的采样参数快照（首帧携带；调试入口回显用） */
  effectiveParameters?: AiAgentModelParameters | null;
  /**
   * 以下字段仅在 done=true 的结束帧携带：供气泡落盘 seq 与元信息，
   * 让工具栏出现即带反馈定位与模型/时间信息（缺 seq 不展示反馈入口）。
   */
  /** 本轮助手消息 seq（会话内递增；落库失败/零产出时缺省） */
  assistantSeq?: null | number;
  /** 服务端完成时间（UTC ISO 8601） */
  completedAt?: null | string;
  /** 本轮输入 Token（上游未返回时缺省，前端不得渲染为 0） */
  inputTokens?: null | number;
  /** 本轮输出 Token（上游未返回时缺省） */
  outputTokens?: null | number;
  /** 本轮耗时毫秒（上游未返回时缺省） */
  durationMs?: null | number;
  /**
   * Push 运行标识（仅长任务/自动运行轮次携带）：供前端在纠偏/停止时定位 runId，
   * 首次非空即记录，后续帧不覆盖。
   */
  pushRunId?: AiChatId | null;
}

/* ==================== 回答反馈（三端共享文案与上限，单一来源） ==================== */

/** 反馈评级（与后端 AiFeedbackRatings 对齐）。 */
export const AI_FEEDBACK_RATINGS = ['good', 'bad'] as const;

export type AiFeedbackRating = (typeof AI_FEEDBACK_RATINGS)[number];

export function isAiFeedbackRating(
  value: null | string | undefined,
): value is AiFeedbackRating {
  return value === 'good' || value === 'bad';
}

/** 反馈原因标签稳定码（禁止自由录入未知码；前后端共享同一清单）。 */
export const AI_FEEDBACK_REASON_CODES = [
  'incorrect',
  'irrelevant',
  'incomplete',
  'outdated',
  'citation_mismatch',
  'other',
] as const;

export type AiFeedbackReasonCode = (typeof AI_FEEDBACK_REASON_CODES)[number];

export interface AiFeedbackReasonOption {
  code: AiFeedbackReasonCode;
  label: string;
}

/**
 * 原因标签文案：三端只消费本常量，不在组件内重复硬编码枚举。
 */
export const AI_FEEDBACK_REASONS: readonly AiFeedbackReasonOption[] = [
  { code: 'incorrect', label: '内容错误' },
  { code: 'irrelevant', label: '答非所问' },
  { code: 'incomplete', label: '回答不完整' },
  { code: 'outdated', label: '信息过时' },
  { code: 'citation_mismatch', label: '引用不匹配' },
  { code: 'other', label: '其他' },
];

/** 单条反馈最多可勾选的原因标签数（与服务端 AiFeedbackReasons.MaxTagsPerFeedback 一致）。 */
export const AI_FEEDBACK_MAX_REASON_TAGS = 3;

/** 备注最大字符数（与服务端 AiFeedbackReasons.MaxCommentLength 一致）。 */
export const AI_FEEDBACK_MAX_COMMENT_LENGTH = 200;

/** 原因码是否合法（用于历史脏数据兜底过滤，未知码直接忽略）。 */
export function isAiFeedbackReasonCode(
  value: null | string | undefined,
): value is AiFeedbackReasonCode {
  return AI_FEEDBACK_REASON_CODES.includes(value as AiFeedbackReasonCode);
}

/** 原因码 → 中文文案；未知码原样返回，避免展示空白。 */
export function aiFeedbackReasonLabel(code: string): string {
  return AI_FEEDBACK_REASONS.find((item) => item.code === code)?.label ?? code;
}

/** 一条助手回答的反馈（会话归属人可见；未反馈为 null）。 */
export interface AiTurnFeedback {
  rating: AiFeedbackRating;
  /** 稳定码，已去重且 ≤3；缺省按空数组处理 */
  reasonTags: string[];
  comment?: null | string;
  /** 最近一次反馈时间（UTC ISO 8601） */
  updateTime?: null | string;
}

/** 提交/更新反馈请求体（PUT；幂等 upsert）。 */
export interface SetAiTurnFeedbackRequest {
  rating: AiFeedbackRating;
  reasonTags?: null | string[];
  comment?: null | string;
}

/**
 * 引用补帧（SSE `event: citations`）：流结束后由服务端下发，字段与 AiChatStreamChunk 对齐，
 * 供前端在 done 之前刷新引用面板；旧宿主不支持该事件名时退回 done 帧内的 citations。
 */
export interface AiChatCitationsFrame {
  sessionId: string;
  phase?: null | string;
  delta?: string;
  done?: boolean;
  modelKey?: null | string;
  degradedFrom?: null | string;
  citations?: AiChatCitation[] | null;
  /** 引用审计摘要（total/verified/unverified/mode）；strict 帧已剔除未核实引用 */
  audit?: AiCitationAuditSummary | null;
  agentId?: AiChatId | null;
  agentVersionId?: AiChatId | null;
  scopeKind?: null | string;
  scopeId?: AiChatId | null;
}

/* ==================== 交互对话运行态控制（停止 / 追加 / 查询） ==================== */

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

/** 交互运行快照（GET /ai/chat/runs/{runId}；纯内存，不落库）。 */
export interface AiChatRunSnapshot {
  runId: AiChatId;
  sessionId: string;
  status: AiChatRunStatus | string;
  appendedCount: number;
  startedAt: string;
  lastActivityAt: string;
}

/**
 * SSE 控制帧负载（`event: run` / `input_accepted` / `stopped` / `end`）：
 * 事件名为 SSE event 字段，此处锁定 data 序列化形态，防止重构改名字段。
 */
export interface AiChatRunStartedFrame {
  runId: AiChatId;
  sessionId: null | string;
}

/** 追加入队回执：appendedCount 为当前已接受条数。 */
export interface AiChatRunInputAcceptedFrame {
  runId: AiChatId;
  status: AiChatRunStatus | string;
  appendedCount: number;
}

/** 停止/终态控制帧：status 为运行终态。 */
export interface AiChatRunEndedFrame {
  runId: AiChatId;
  status: AiChatRunStatus | string;
}

/** 子智能体调用展示信息（与后端 AiSubAgentCallInfo 一致）。 */
export interface AiSubAgentCallInfo {
  name: string;
  durationMs: number;
  inputTokens: number;
  outputTokens: number;
}

/** 会话列表项（GET /ai/session/list；不含消息正文） */
export interface AiSessionSummaryItem {
  sessionId: string;
  modelKey: string;
  agentId?: AiChatId | null;
  agentVersionId?: AiChatId | null;
  title: string;
  turnCount: number;
  lastMessageAt: string;
  /** 会话检索作用域；`knowledge` 时前端据此恢复库内问答作用域。 */
  scopeKind?: null | string;
  scopeId?: AiChatId | null;
}

/** 单条历史消息（GET /ai/session/{id}/turns；seq 会话内递增） */
export interface AiSessionTurnItem {
  seq: number;
  role: AiChatRole;
  content: string;
  modelKey?: null | string;
  degradedFrom?: null | string;
  createTime: string;
  /** 本轮附件元数据（历史回显；不返回字节） */
  attachments?: AiChatAttachment[] | null;
  /** 服务端按当前用户与知识库权限过滤后的引用。 */
  citations?: AiChatCitation[] | null;
  /** 已落库的思考内容（非空时历史气泡按实时流同样的折叠区回放） */
  reasoningContent?: null | string;
  /** 本轮输入 Token（仅助手行有值；用户行恒 0，前端不展示） */
  inputTokens?: number;
  /** 本轮输出 Token（仅助手行有值） */
  outputTokens?: number;
  /** 本轮耗时毫秒（仅助手行有值；缺省按缺失态处理，不渲染为 0） */
  durationMs?: number;
  /** 历史反馈回显；未反馈为 null */
  feedback?: AiTurnFeedback | null;
}

/* ==================== 管理端回答反馈分析（只读） ==================== */

/** 回答反馈总览指标（GET /ai/feedback/overview）。 */
export interface AiFeedbackOverview {
  /** 统计窗口天数（含今天，夹在 1–90） */
  days: number;
  totalAssistantTurns: number;
  ratedCount: number;
  goodCount: number;
  badCount: number;
  /** 好评率 = good / rated；分母为 0 时为 null（前端展示「—」） */
  likeRate?: null | number;
  /** 反馈覆盖率 = rated / total；分母为 0 时为 null */
  feedbackRate?: null | number;
}

/** 管理端反馈明细行（GET /ai/feedback/list）；只读脱敏，不提供会话跳转。 */
export interface AiFeedbackRecordItem {
  sessionId: string;
  seq: number;
  userId?: null | number | string;
  userName?: null | string;
  modelKey?: null | string;
  modelName?: null | string;
  /** 降级来源模型标识（非空表示本轮发生过降级） */
  degradedFrom?: null | string;
  agentId?: null | number | string;
  agentName?: null | string;
  rating: string;
  reasonTags: string[];
  comment?: null | string;
  /** 回答摘要（服务端截断 ≤200 字） */
  contentSnippet: string;
  citationCount: number;
  feedbackTime?: null | string;
}

/** 反馈明细分页查询参数（GET /ai/feedback/list）。 */
export interface AiFeedbackQueryFilter {
  /**
   * 未显式传时间区间时的回退窗口（天，夹在 1–90）。
   * 与 beginTime/endTime 同时存在时以显式区间为准（后端 ResolveWindow 语义）。
   */
  days?: number;
  beginTime?: null | string;
  endTime?: null | string;
  rating?: null | string;
  modelKey?: null | string;
  agentId?: null | number | string;
  reasonTag?: null | string;
  pageNum?: number;
  pageSize?: number;
}

/** 压缩记录（GET /ai/session/{sessionId}/compactions）：某轮之前的历史被折叠为摘要。 */
export interface AiChatCompactionItem {
  id: AiChatId;
  sessionId: string;
  modelKey?: null | string;
  agentId?: AiChatId | null;
  agentVersionId?: AiChatId | null;
  /** 压缩覆盖到的最大轮次序号（该轮及之前被折叠） */
  throughSeq: number;
  summary: string;
  /** 被折叠的轮数（一问一答为一轮） */
  droppedTurns: number;
  /** Trigger=用户/系统触发；Passive=上下文被动压缩 */
  source: string;
  createdTime: string;
}

/** 轮次分页结果（hasMore=true 表示还有更早轮次可加载） */
export interface AiSessionTurnsResult {
  sessionId: string;
  turns: AiSessionTurnItem[];
  hasMore: boolean;
}

/** 可选模型（对话页下拉；不含端点与密钥） */
export interface AiModelOption {
  modelKey: string;
  displayName: string;
  provider?: null | string;
  supportsTools: boolean;
  isDefault: boolean;
  /** 是否支持图片输入（视觉模型）；false 时带图会被服务端显式拒绝 */
  supportsVision?: boolean;
}

/** 运行时信息（GET /ai/config） */
export interface AiRuntimeInfo {
  /** 总开关开启且至少有一个启用模型 */
  enabled: boolean;
  /** 系统默认模型 */
  defaultModelKey?: null | string;
  /** 当前用户上次选择的模型（悬空时为 null） */
  userDefaultModelKey?: null | string;
  maxMessages: number;
  sessionTtlMinutes: number;
  tools: string[];
  models: AiModelOption[];
  /** 已发布智能体（服务端已按当前端适用性过滤）。 */
  agents?: AiAgentOption[];
  /** 默认已发布智能体。 */
  defaultAgentId?: AiChatId | null;
  /** 是否开放对话附件（管理员开关） */
  attachmentEnabled: boolean;
  /** 单轮附件数量上限 */
  attachmentMaxFiles: number;
  /** 是否要求显式同意"上传内容将发送给第三方模型" */
  attachmentRequireConsent: boolean;
  /** 当前用户是否已确认同意（requireConsent=true 时才有意义） */
  attachmentConsented: boolean;
  /** 是否启用长期记忆（关闭时隐藏记忆入口与相关提示） */
  memoryEnabled?: boolean;
  /** 是否启用思考过程（关闭时即使模型配置了推理档位也不展示） */
  reasoningEnabled?: boolean;
  /** 是否启用推荐问题（服务端生成） */
  recommendationEnabled?: boolean;
  /** 是否启用远程文件解析工具 */
  remoteFileEnabled?: boolean;
}

/** 上下文分类估算项（key 对应后端 AiContextUsageCategoryKeys 稳定字符串）。 */
export interface AiContextUsageCategory {
  key: string;
  tokens: number;
}

/** 上下文用量（GET /ai/session/{sessionId}/context-usage）。 */
export interface AiContextUsage {
  /** 已用 token（最近落库轮次的分类之和；无快照时为保留历史与摘要估算） */
  usedTokens: number;
  /** token 预算（模型上下文窗口 token；未配置模型窗口时为会话字符预算折算的上界） */
  budgetTokens: number;
  /** 使用率 0–1（token 口径，usedTokens / budgetTokens） */
  percent: number;
  /** 是否已裁剪历史（可能已生成摘要） */
  compacted: boolean;
  /** 库内摘要的估算 token */
  summaryTokens: number;
  /** 保留的轮数（一问一答为一轮） */
  retainedTurns: number;
  /** 保留的消息数 */
  retainedMessages: number;
  /** 最近一次落库轮次的分类 token 估算；首轮完成前为 null */
  breakdown?: AiContextUsageCategory[] | null;
}

/** 记忆类型稳定码。 */
export type AiMemoryType = 'fact' | 'other' | 'preference' | 'task';

/** 用户记忆条目（GET /ai/memory/list）。 */
export interface AiMemoryItem {
  id: AiChatId;
  agentId?: AiChatId | null;
  memoryType: AiMemoryType;
  content: string;
  keywords?: null | string;
  importance: number;
  expireTime?: null | string;
  status: string;
  createTime?: null | string;
  updateTime?: null | string;
  /** 派生：是否启用（治理页状态标识，不落库） */
  isEnabled: boolean;
  /** 派生：是否已过期（治理页状态标识，不落库） */
  isExpired: boolean;
}

/** 新增/合并结果（POST /ai/memory）：merged=true 表示命中近似重复并更新了既有记忆。 */
export interface AiMemorySaveResult {
  id: AiChatId;
  merged: boolean;
}

/** 记忆配额（GET /ai/memory/quota）：used 为活跃条数（启用且未过期），limit 为单用户上限。 */
export interface AiMemoryQuotaVo {
  used: number;
  limit: number;
}

/** 新增记忆（POST /ai/memory）。 */
export interface AiMemoryCreateRequest {
  memoryType: AiMemoryType;
  content: string;
  keywords?: null | string;
  importance?: null | number;
  expireTime?: null | string;
  agentId?: AiChatId | null;
}

/** 更正记忆（PUT /ai/memory/{id}；类型不可改）。 */
export interface AiMemoryUpdateRequest {
  content: string;
  keywords?: null | string;
  importance?: null | number;
  expireTime?: null | string;
}

/** 业务端可见的已发布智能体摘要（对齐 `AiKnowledgeCatalogAgentVo`）。 */
export interface AiKnowledgeCatalogAgent {
  agentId: AiChatId;
  agentKey: string;
  agentName: string;
}

/** 业务端只读知识库目录项（GET /ai/knowledge/catalog）。 */
export interface AiKnowledgeCatalogItem {
  id: AiChatId;
  /** 知识库业务编码（AIKB 规则生成，只读展示） */
  code: string;
  name: string;
  description?: null | string;
  documentCount: number;
  readyDocumentCount: number;
  canRead: boolean;
  updateTime?: null | string;
  /** 已发布且绑定该知识库的智能体；为空表示暂不可直接提问 */
  agents?: AiKnowledgeCatalogAgent[];
}

/** 业务端知识库详情（对齐 `AiKnowledgeCatalogDetailVo`，不返回状态与查询能力）。 */
export interface AiKnowledgeCatalogDetail {
  id: AiChatId;
  /** 知识库业务编码（AIKB 规则生成，只读展示） */
  code: string;
  name: string;
  description?: null | string;
  documentCount: number;
  readyDocumentCount: number;
  failedDocumentCount: number;
  syncingDocumentCount: number;
  canRead: boolean;
  updateTime?: null | string;
  /** 已发布且绑定该知识库的智能体；为空表示暂不可直接提问 */
  agents?: AiKnowledgeCatalogAgent[];
}

/** 业务端知识文档（GET /ai/knowledge/catalog/{id}/documents，服务端分页）。 */
export interface AiKnowledgeCatalogDocument {
  id: AiChatId;
  /** 知识文档业务编码（KBDOC 规则生成，全局唯一，只读展示） */
  code: string;
  knowledgeId: AiChatId;
  fileName: string;
  contentType?: null | string;
  fileSize: number;
  status: string;
  vectorSyncStatus: string;
  chunkCount: number;
  indexedAt?: null | string;
  createTime?: null | string;
  /** 原文下载能力位：直传恒 true，导入文档取决于源文档下载权限（仅用于按钮显隐，服务端独立复核） */
  canDownloadOriginal?: boolean;
}

/** 知识分段（GET /ai/knowledge/catalog/{id}/documents/{documentId}/chunks；不含向量本体）。 */
export interface AiKnowledgeChunk {
  id: AiChatId;
  documentId: AiChatId;
  chunkNo: number;
  indexGeneration: number;
  /** 命中正文（已含 PrefixText 前缀） */
  content: string;
  prefixText: string;
  startPosition: number;
  endPosition: number;
  heading?: null | string;
  page?: null | number;
  tokenCount: number;
  /** 父子分块的父块键；隐藏父行不返回 */
  parentKey?: null | string;
  hasVector: boolean;
  vectorTargetId?: AiChatId | null;
}

/** 分页结果（与后端 PageResult 一致，避免各端重复声明） */
export interface AiPageResult<T> {
  rows: T[];
  total: number;
}

/** 附件上传结果（/ai/attachment；与后端 SysOssUploadVo 对齐） */
export interface AiUploadResult {
  ossId: string;
  url: string;
  fileName?: null | string;
}

/**
 * 额度主体类型（与后端 AiQuotaSubjectType 对齐）：
 * - `User`：用户直配（永远优先）；
 * - `Dept`：部门（沿部门链就近命中）；
 * - `Role`：角色（多角色按维度取严）；
 * - `Global`：全局默认（主体 ID 固定 0）。
 */
export type AiQuotaSubjectType = 'Dept' | 'Global' | 'Role' | 'User';

/**
 * 额度来源码（snake_case，与后端 AiQuotaSources.ToCode 对齐）：
 * 用户/部门/角色/全局各自区分具体模型与通配，最后回落到模型默认。
 */
export type AiQuotaSourceCode =
  | 'dept_specific'
  | 'dept_wildcard'
  | 'global_specific'
  | 'global_wildcard'
  | 'model_default'
  | 'role_specific'
  | 'role_wildcard'
  | 'user_specific'
  | 'user_wildcard';

/** 额度绑定分页过滤器（GET /ai/quota/page） */
export interface AiQuotaQueryFilter {
  /** User / Dept / Role / Global；空 = 全部 */
  subjectType?: AiQuotaSubjectType | null | string;
  subjectId?: null | number | string;
  policyId?: null | number | string;
  /** 具体模型；空 = 不筛选 */
  modelKey?: null | string;
  /** 策略名称 / 模型标识 / 备注模糊匹配 */
  keyword?: null | string;
  pageNum?: number;
  pageSize?: number;
}

/** 额度策略业务对象（新增/修改） */
export interface AiQuotaPolicyBo {
  id?: null | number | string;
  name?: null | string;
  /** 每日调用次数上限（0 = 不限） */
  dailyCallLimit?: number;
  /** 每日 token 上限（0 = 不限） */
  dailyTokenLimit?: number;
  remark?: null | string;
}

/** 额度策略视图（管理端列表/详情） */
export interface AiQuotaPolicyVo {
  id: number | string;
  name: string;
  dailyCallLimit: number;
  dailyTokenLimit: number;
  remark?: null | string;
  /** 被多少个绑定引用（删除保护与「影响面」提示） */
  boundCount: number;
  updateTime?: null | string;
}

/** 额度策略下拉项 */
export interface AiQuotaPolicyOptionVo {
  id: number | string;
  name: string;
  dailyCallLimit: number;
  dailyTokenLimit: number;
}

/** 额度策略分页过滤器（GET /ai/quota/policy/page） */
export interface AiQuotaPolicyQueryFilter {
  /** 策略名称 / 备注模糊匹配 */
  keyword?: null | string;
  pageNum?: number;
  pageSize?: number;
}

/** 额度绑定业务对象（新增） */
export interface AiQuotaAssignmentBo {
  policyId?: null | number | string;
  subjectType?: AiQuotaSubjectType | null | string;
  /** Global 固定 0 */
  subjectId: number | string;
  /** 模型标识；空 = 该主体的全部模型通配 */
  modelKey?: null | string;
}

/** 批量绑定业务对象（多主体一次下发） */
export interface AiQuotaAssignmentBatchBo {
  policyId?: null | number | string;
  subjectType?: AiQuotaSubjectType | null | string;
  subjectIds: Array<number | string>;
  modelKey?: null | string;
  /** skip（默认，跳过已存在）/ overwrite（覆盖为所选策略） */
  onConflict?: 'overwrite' | 'skip';
}

/** 绑定修改业务对象：主体与模型不可改，只允许换策略 */
export interface AiQuotaAssignmentUpdateBo {
  id: number | string;
  policyId?: null | number | string;
}

/** 批量绑定结果计数 */
export interface AiQuotaBatchResultVo {
  created: number;
  skipped: number;
  overwritten: number;
}

/** 试算候选来源（含未生效的候选） */
export interface AiQuotaContributorVo {
  source: AiQuotaSourceCode | string;
  sourceName: string;
  subjectType: string;
  subjectId: number | string;
  subjectName?: null | string;
  callLimit: number;
  tokenLimit: number;
  appliedCall: boolean;
  appliedToken: boolean;
}

/** 额度试算结果（GET /ai/quota/effective） */
export interface AiQuotaEffectiveVo {
  userId: number | string;
  modelKey: string;
  callLimit: number;
  tokenLimit: number;
  source: AiQuotaSourceCode | string;
  sourceName: string;
  contributors: AiQuotaContributorVo[];
}

/** 额度绑定视图（管理端列表/详情，与后端 AiQuotaAssignmentVo 对齐） */
export interface AiQuotaAssignmentVo {
  id: number | string;
  policyId: number | string;
  policyName: string;
  subjectType: string;
  subjectId: number | string;
  /** 用户昵称 / 部门名 / 角色名；Global 为 null */
  subjectName?: null | string;
  /** 用户账号（仅用户主体） */
  subjectCode?: null | string;
  /** 用户所属部门名（仅用户主体） */
  subjectGroupName?: null | string;
  /** 主体是否仍存在且启用（失效绑定标黄并可清理） */
  subjectActive: boolean;
  /** 覆盖人数（部门=子树启用用户数、角色=成员数） */
  coveredUserCount?: null | number;
  modelKey?: null | string;
  dailyCallLimit: number;
  dailyTokenLimit: number;
  remark?: null | string;
  updateTime?: null | string;
}

/**
 * 当前用户的生效额度与今日已用量（GET /ai/quota/my）。
 * 权限 `ai:chat:use`；模型由调用方按当前会话绑定模型传入。
 */
export interface AiMyQuotaVo {
  modelKey?: null | string;
  /** 每日次数上限（0 = 不限） */
  callLimit: number;
  /** 每日 token 上限（0 = 不限） */
  tokenLimit: number;
  usedCalls: number;
  usedTokens: number;
  remainingCalls: number;
  remainingTokens: number;
  /** 命中档位来源码（snake_case） */
  source: AiQuotaSourceCode | string;
  /** 来源中文名（后端兜底文案） */
  sourceName: string;
}

/* ==================== 知识库召回测试与限制（/ai/knowledge/preview、/limits） ==================== */

/** 元数据过滤条件；op 取值见后端元数据过滤操作符白名单 */
export interface AiMetadataFilterCondition {
  key: string;
  op: string;
  value?: null | string;
}

/** 元数据过滤组；logic 为 and（默认）或 or */
export interface AiMetadataFilter {
  conditions: AiMetadataFilterCondition[];
  logic?: string;
}

/** 召回测试入参；includeTrace=false 时响应保持精简，不产生额外模型调用 */
export interface AiKnowledgePreviewPayload {
  knowledgeIds: AiChatId[];
  query: string;
  topK?: number;
  threshold?: number;
  rerankModelKey?: string;
  /** 是否返回召回链路调试信息；默认 false 时响应体与既有调用方逐位一致 */
  includeTrace?: boolean;
  /** 元数据过滤条件（可选）；只收窄当前可见文档范围，绝不放宽权限 */
  metadataFilter?: AiMetadataFilter | null;
  /** 半自动过滤的键集合（可选）；未列出的键不参与求值 */
  metadataKeys?: null | string[];
  /** 是否启用多查询扩展；仅在目标库开启库级开关时可用 */
  enableQueryExpansion?: boolean;
}

/** 三路相似度分解；仅召回测试（includeTrace=true）返回 */
export interface AiKnowledgeSimilarityBreakdown {
  term: number;
  vector: number;
  hybrid: number;
}

/** 单条召回候选；坐标字段供原文定位与高亮使用 */
export interface AiKnowledgePreviewItem {
  knowledgeId: AiChatId;
  knowledgeName: string;
  documentId: AiChatId;
  /** 知识库文档业务编码（KBDOC） */
  documentCode: string;
  fileName: string;
  chunkId: AiChatId;
  chunkNo: number;
  snippet: string;
  score: number;
  /** 命中片段在原文中的起始字符偏移（用于引用定位） */
  startPosition: number;
  /** 命中片段在原文中的结束字符偏移（不含） */
  endPosition: number;
  /** 所属标题（结构化解析前为空） */
  heading?: null | string;
  /** 所属页码（分页格式；无分页概念时为空） */
  page?: null | number;
  /** 页内纵坐标（pt，左上原点 y 向下）；缺失时为 null */
  top?: null | number;
  /** 页内横坐标（pt）；缺失时为 null */
  left?: null | number;
  /** 命中高亮区间（相对 snippet）；无命中时为 null */
  highlightRanges?: AiHighlightRange[] | null;
  /** 三路相似度分解；仅 includeTrace=true 时返回 */
  similarityBreakdown?: AiKnowledgeSimilarityBreakdown | null;
}

/** 单条召回通道的命中数；fallbackReason 非空表示该通道降级或未启用 */
export interface AiKnowledgePreviewChannel {
  channel: string;
  hitCount: number;
  fallbackReason?: null | string;
}

/** 单个后处理阶段的候选数变化；note 非空表示该阶段被跳过或降级 */
export interface AiKnowledgePreviewStage {
  stage: string;
  before: number;
  after: number;
  note?: null | string;
}

/** 召回链路轨迹；仅 includeTrace=true 返回 */
export interface AiKnowledgePreviewTrace {
  channels: AiKnowledgePreviewChannel[];
  stages: AiKnowledgePreviewStage[];
  /** 粗排池大小；未进入粗排链路时缺省 */
  coarseTopK?: null | number;
  /** Knn 两段融合第二段的候选 ID 数；其他融合模式缺省 */
  knnSecondPassIds?: null | number;
  /** 词项相似度明细，键为分段 ID；非 Knn 模式缺省 */
  termSimilarities?: null | Record<string, number>;
}

/** 召回测试结果 */
export interface AiKnowledgePreviewResult {
  items: AiKnowledgePreviewItem[];
  elapsedMilliseconds: number;
  /** 仅当请求带 includeTrace=true 时返回 */
  trace?: AiKnowledgePreviewTrace | null;
}

/** 上传与召回测试的服务端下发限制（GET /ai/knowledge/limits） */
export interface AiKnowledgeLimits {
  maxDocumentBytes: number;
  allowedExtensions: string[];
  /** 明确不支持的音视频扩展名（后端下发，命中时给出专用文案） */
  rejectedExtensions: string[];
  /** 召回测试默认召回条数（后端单一来源下发，避免前端硬编码漂移） */
  defaultTopK: number;
  /** 召回测试默认相似度阈值 */
  defaultThreshold: number;
  /** 召回测试同查库数上限（后端单一来源下发，选择器提示与拒绝阈值共用） */
  maxPreviewTargets: number;
}

/**
 * 自动运行记录 / 编排契约拆分为独立文件：本文件已 57+ 导出，
 * 新增运行态或编排类型时写入 `./agent-run.js`、`./orchestration.js` 并在此 re-export。
 */
export * from './agent-run.js';
export * from './auto-task.js';
export * from './eval.js';
export * from './knowledge-compile.js';
export * from './knowledge-graph.js';
export * from './orchestration.js';
export * from './push-turn.js';
export * from './retrieval-tools.js';
