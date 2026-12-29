/**
 * 知识图谱契约（三端唯一类型来源）。
 *
 * 与后端对应关系：
 * - `AiKnowledgeCompileSettingsVo` / `AiKnowledgeGraphSummaryVo`
 *   → `MudAdmin.Api.Contracts.AI`
 * - `AiKnowledgeCompileSettingsBo` → `MudAdmin.Modules.AIKnowledge.Core.Dtos`
 *
 * 该文件禁止引入任何运行时依赖：只用 type/interface。
 */

/** 雪花 ID 在全局 JSON 管线中按字符串返回，同时兼容数字 */
export type AiKnowledgeGraphId = number | string;

/**
 * 库级编译设置（有效值口径）：bool 为「库级覆盖已解析」后的最终生效值，
 * null 表示该库未设置覆盖、沿用全局默认。
 */
export interface AiKnowledgeCompileSettingsVo {
  knowledgeId: AiKnowledgeGraphId;
  graphEnabled: boolean;
  ontologyEnabled: boolean;
  /** Claim 事实抽取有效开关（库级覆盖已解析） */
  claimsEnabled?: boolean;
  /** 编译总开关有效值（库级覆盖已解析）；关闭时编译请求入队即跳过且不调用模型 */
  compileEnabled?: boolean;
  /** 是否已设置库级覆盖：true 表示当前生效值来自库级而非全局默认 */
  compileOverridden?: boolean;
  graphOverridden?: boolean;
  ontologyOverridden?: boolean;
  claimsOverridden?: boolean;
  /** 四个开关的全局默认值，供设置卡渲染「跟随全局 / 开启 / 关闭」三态 */
  globalCompileEnabled?: boolean;
  globalGraphEnabled?: boolean;
  globalOntologyEnabled?: boolean;
  globalClaimsEnabled?: boolean;
  /** 乐观锁版本；修改设置必须回传 */
  version: number;
}

/**
 * 修改库级编译设置入参。
 * graphEnabled / ontologyEnabled / claimsEnabled / compileEnabled 传 null 表示清除库级覆盖、回落全局开关。
 */
export interface AiKnowledgeCompileSettingsUpdatePayload {
  id?: AiKnowledgeGraphId;
  version: number;
  graphEnabled?: boolean | null;
  ontologyEnabled?: boolean | null;
  claimsEnabled?: boolean | null;
  compileEnabled?: boolean | null;
}

/**
 * 图谱摘要：产物规模与抽取降级概况。
 * extractionSkippedCount 为图谱或本体抽取失败被降级的文档数（编译本身仍完成），
 * 供运维判断是否值得重新开启或重编。
 */
export interface AiKnowledgeGraphSummaryVo {
  knowledgeId: AiKnowledgeGraphId;
  graphEnabled: boolean;
  ontologyEnabled: boolean;
  documentCount: number;
  readyCount: number;
  failedCount: number;
  entityCount: number;
  relationCount: number;
  assertionCount: number;
  extractionSkippedCount: number;
}
