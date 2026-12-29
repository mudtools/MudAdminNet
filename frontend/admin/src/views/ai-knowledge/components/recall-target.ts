/** 召回目标库：单元素为单库模式（可用元数据过滤/库级重排默认值），多元素为跨库对比模式。 */
export interface RecallTarget {
  id: string;
  name: string;
  readyCount: number;
  /** 停用库禁选；缺省视为启用（工作台摘要路径不带该字段） */
  enabled?: boolean;
  /** 向量模型不可用（如模型被删）：禁选并在提交前拦截；缺省视为可用 */
  embeddingModelUnavailable?: boolean;
  rerankModelKey?: null | string;
  metadataSchemaJson?: null | string;
  /** 库级查询增强开关；开启后召回测试可选启用多查询扩展 */
  queryExpansionEnabled?: boolean;
}
