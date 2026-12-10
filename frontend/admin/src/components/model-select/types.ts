/**
 * 模型选择通用类型。
 *
 * - `ModelPurpose`：选择用途。Chat 对话 / Embedding 向量 / Rerank 重排 / Vision 视觉（Chat 且支持图片）。
 * - `ModelSource`：数据来源。knowledge 用知识库域专用接口（已按用途收窄、带维度与启停）；
 *   system 用通用模型清单（按 `modelType` 前端收口）。
 */
export type ModelPurpose = 'Chat' | 'Embedding' | 'Rerank' | 'Vision';

export type ModelSource = 'knowledge' | 'system';

/** 归一化后的下拉选项：`value` 即 modelKey，label 已拼接展示名/停用/维度。 */
export interface ModelOption {
  value: string;
  label: string;
  disabled?: boolean;
  dimension?: null | number;
}
