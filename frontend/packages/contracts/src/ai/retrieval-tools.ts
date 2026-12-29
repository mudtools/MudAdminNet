/**
 * Agentic 检索工具名契约（三端唯一常量来源）。
 *
 * 与后端 `MudAdmin.Api.Contracts.AI.AiRetrievalToolNames` 对齐：
 * 这些名字是智能体工具挂载值（`AiAgentSkillsConfig.ToolNames`）的一部分，
 * 运行期可见性仍由工具目录与授权决定，常量只用于预填、展示与轨迹聚合。
 */

export const AiRetrievalToolNames = {
  /** 语义检索（一轮 Agentic 检索的计数单位） */
  SearchKnowledge: 'search_knowledge',
  /** 按分段精读 */
  ReadChunk: 'read_chunk',
  /** 列出知识库文档 */
  ListDocuments: 'list_documents',
  /** 结构树逐层下钻导航 */
  NavigateTree: 'navigate_tree',
  /** 图谱邻接遍历（实体关系有界扩展） */
  GraphExplore: 'graph_explore',
  /** 本体三元组按需检索 */
  TraverseOntology: 'traverse_ontology',
  /** 可见分段正则/关键词全文定位 */
  GrepChunks: 'grep_chunks',
  /** 按元数据 schema 结构化过滤文档 */
  SearchMetadata: 'search_metadata',
} as const;

export type AiRetrievalToolName =
  (typeof AiRetrievalToolNames)[keyof typeof AiRetrievalToolNames];

/** 全部检索工具名（保序）；用于模板预填与前端校验 */
export const AI_RETRIEVAL_TOOL_NAMES: readonly AiRetrievalToolName[] = [
  AiRetrievalToolNames.SearchKnowledge,
  AiRetrievalToolNames.ReadChunk,
  AiRetrievalToolNames.ListDocuments,
  AiRetrievalToolNames.NavigateTree,
  AiRetrievalToolNames.GraphExplore,
  AiRetrievalToolNames.TraverseOntology,
  AiRetrievalToolNames.GrepChunks,
  AiRetrievalToolNames.SearchMetadata,
];

/**
 * 检索工具展示名（与后端 `AiToolDisplayNames` 登记一致）。
 *
 * 多数检索工具的阶段帧只带 `phaseText`（形如「正在调用「知识检索」」）而不带工具名，
 * 因此 `chat.ts` 用该集合识别检索轮次并生成「检索中（第 N 轮）」；
 * 后端若调整展示名，这里需同步。
 */
export const AI_RETRIEVAL_TOOL_DISPLAY_NAMES: readonly string[] = [
  '知识检索',
  '知识精读',
  '知识文档清单',
  '知识结构导航',
  '知识图谱遍历',
  '知识本体检索',
  '知识全文定位',
  '知识元数据筛选',
];

/**
 * 导航类工具的固定阶段文案（与需求 FR-13.1、后端 `AiTurnEngine.ResolveToolPhaseText` 对齐）。
 *
 * 这五个工具按需求不下发「正在调用「展示名」」，而是直接给出可辨识的检索阶段；
 * 识别检索轮次时必须同时命中该集合，否则导航调用不会计入「检索中（第 N 轮）」。
 */
export const AI_RETRIEVAL_TOOL_PHASE_TEXTS: readonly string[] = [
  '正在浏览文档目录',
  '正在遍历知识图谱',
  '正在检索知识本体',
  '正在定位关键词',
  '正在筛选元数据',
];
