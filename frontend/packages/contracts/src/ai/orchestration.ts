/**
 * 智能体编排共享契约（三端唯一类型来源）。
 *
 * 与后端对应关系：
 * - `AiWorkflowDsl/AiWorkflowNode/AiWorkflowEdge/AiWorkflowVariable/AiWorkflowLayoutItem`
 *   → `MudAdmin.Api.Contracts.AI`（DSL 顶层带 schemaVersion，节点参数为可扩展 JSON）
 * - `AiNodeComponentDescriptor` → `IAiNodeComponentRegistry.List()`（GET /ai/orchestration/components）
 * - `AiOrchestrationCompileIssue/Result` → `POST /ai/orchestration/compile`
 * - `AiAgentTemplateDto/AiAgentTemplateApplyRequest` → `ai/orchestration/templates/**`
 * - `AiWorkflowRunSummary` → `GET ai/orchestration/runs`；`AiOrchestrationPendingSnapshot` →
 *   `GET ai/orchestration/runs/{runId}/pending`；`AiOrchestrationResumeResult` →
 *   `POST ai/orchestration/runs/{runId}/resume`（前端通道）
 *
 * 该文件禁止引入任何运行时依赖：只用 type/interface。雪花 ID 在全局 JSON 管线中
 * 按字符串返回，这里保持内联联合，避免子路径产物耦合。
 */

import type { AiPendingAction } from './index.js';

/** 编排模式：config 单 Agent 配置式（现状）/ graph 声明式 DAG；与 Mode(single/hierarchical) 语义隔离 */
export type AiOrchestrationMode = 'config' | 'graph';

/** 边语义：拓扑只有 nodes + edges 两份唯一事实，边必须显式声明语义 */
export type AiEdgeKind = 'branch' | 'fan_in' | 'fan_out' | 'sequential';

/** 图节点：nodeId 唯一标识节点实例，允许同类型组件多实例；params 由描述符 paramSchema 校验 */
export interface AiWorkflowNode {
  nodeId: string;
  type: string;
  name: string;
  /** 节点参数为可扩展 JSON；null/缺省表示未配置，编译期按 paramSchema 判定 */
  params?: null | Record<string, unknown>;
  displayName?: null | string;
  /**
   * 非空表示该节点是 Loop/Parallel 子图宏的成员（宏作用域内唯一归属）。
   * 语义哈希同步覆盖，顶层调度器据此排除子节点重复调度。
   */
  parentId?: null | string;
}

/** 图边：dataFrom 指向唯一上游节点时才携带数据；否则仅表达执行次序 */
export interface AiWorkflowEdge {
  from: string;
  to: string;
  kind: AiEdgeKind;
  condition?: null | string;
  dataFrom?: null | string;
}

/** 全局变量声明：type 取 string/number/boolean/json，缺省 string */
export interface AiWorkflowVariable {
  type?: string;
  value?: unknown;
}

/** 画布坐标（仅展示，随草稿保存但不进入语义哈希与编译产物） */
export interface AiWorkflowLayoutItem {
  x?: number;
  y?: number;
}

/**
 * 编排图 DSL。layout 只服务画布展示，不参与语义哈希；
 * 节点参数为可扩展 JSON，由组件描述符 paramSchema 校验，不做封闭强类型。
 */
export interface AiWorkflowDsl {
  /** 当前支持的 DSL 版本；编译器升级时递增并保留旧版兼容窗口 */
  schemaVersion: number;
  nodes: AiWorkflowNode[];
  edges: AiWorkflowEdge[];
  variables?: null | Record<string, AiWorkflowVariable>;
  layout?: null | Record<string, AiWorkflowLayoutItem>;
}

/** 组件描述符：前端调色板、参数表单与后端编译参数校验的单一事实来源 */
export interface AiNodeComponentDescriptor {
  type: string;
  displayName: string;
  category: string;
  /** 不超过 8 字的常显语义副标题，调色板组件名下方灰显 */
  summary: string;
  description: string;
  /** JSON Schema（后端下发，前端不得持有副本）；属性表单按该结构动态渲染 */
  paramSchema: Record<string, unknown>;
  requiredCapabilities: string[];
  supportsStreaming: boolean;
  outputContract: string;
}

/** 编译问题定位：节点 id + 字段（前端按该二元组回显，后端为唯一权威） */
export interface AiOrchestrationCompileIssue {
  nodeId: string;
  field: string;
  code: string;
  message: string;
}

/** 编排编译结果：semanticHash 覆盖 schemaVersion/节点/边/参数/变量，排除布局 */
export interface AiOrchestrationCompileResult {
  success: boolean;
  issues: AiOrchestrationCompileIssue[];
  semanticHash?: null | string;
  schemaVersion: number;
  compilerVersion: string;
}

/**
 * 挂起快照：断线重连按 runId 拉取后重渲染待办卡片。
 * 状态非挂起或检查点无挂起明细时端点返回 null，禁止依赖本地内存态。
 */
export interface AiOrchestrationPendingSnapshot {
  runId: number | string;
  runKey: string;
  nodeId: string;
  nodeType: string;
  actionKind: string;
  formSchemaJson?: null | string;
  pendingAction?: AiPendingAction | null;
  requiredFields: string[];
}

/** 恢复提交：注入用户填写内容或审批结论，按幂等键推进一次 */
export interface AiOrchestrationResumeRequest {
  runKey: string;
  payload: Record<string, unknown>;
}

/** 恢复结果：`advanced=false` 表示 CAS/租约未获取到执行权（并发重复提交或已被回收） */
export interface AiOrchestrationResumeResult {
  advanced: boolean;
  runId: number | string;
  status: string;
  errorCode?: null | string;
}

/** 内置智能体模板（Seeding 声明，模板与用户草稿解耦） */
export interface AiAgentTemplateDto {
  templateKey: string;
  name: string;
  canvasCategory: string;
  description: string;
  orchestrationMode: AiOrchestrationMode;
  workflow?: AiWorkflowDsl | null;
  isDemo?: boolean;
}

/** 「从模板创建」套用请求：只覆盖资产展示字段与知识库选择，编排 DSL 始终取自模板 */
export interface AiAgentTemplateApplyRequest {
  agentKey?: null | string;
  name?: null | string;
  description?: null | string;
  knowledgeIds?: Array<number | string> | null;
}

/** 配置→初始图投影未映射项：界面必须显式展示，不得静默丢弃 */
export interface AiWorkflowProjectionWarning {
  field: string;
  message: string;
  suggestion?: null | string;
}

/** 配置→初始图投影结果（后端唯一实现生成，前端直接写回草稿） */
export interface AiWorkflowProjectionResult {
  workflow: AiWorkflowDsl;
  warnings: AiWorkflowProjectionWarning[];
}
