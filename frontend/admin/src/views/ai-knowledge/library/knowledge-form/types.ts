import type { AiKnowledgePayload } from '@/api/ai/knowledge/model';

/** 折叠分组：默认收起，首屏只保留「建库必须」的字段 */
export type KnowledgeFocusGroup = 'chunking' | 'retrieval';

/** 字段所属区域：basic 常驻，chunking / retrieval 位于折叠面板内 */
export type KnowledgeFieldArea = 'basic' | KnowledgeFocusGroup;

/** 折叠标题「已自定义」计数的取值方式 */
export type KnowledgeCountValue = 'ifTrueOn' | 'self' | 'trimmed';

/** payload 归一化方式，逐字段与原 buildPayload 语义一致 */
export type KnowledgePayloadKind =
  | 'emptyToNull'
  | 'falseBoolean'
  | 'nullableBoolean'
  | 'nullableNumber'
  | 'nullableString'
  | 'raw'
  | 'trimmedOrNull'
  | 'trimmedText';

/** 编辑态回显归一化方式 */
export type KnowledgeFromKind = 'falseFallback' | 'nullFallback' | 'raw';

/**
 * 字段描述表条目：默认值、回显、payload 写入、折叠分组、重建影响与计数方式
 * 全部由这一张表派生，新增字段只改 fields.ts 一处。
 */
export interface KnowledgeFieldDescriptor {
  key: keyof AiKnowledgePayload;
  area: KnowledgeFieldArea;
  defaultValue: AiKnowledgePayload[keyof AiKnowledgePayload];
  /** 是否纳入变更影响清单（名称与描述不参与） */
  trackChange: boolean;
  /** 变更清单内的展示顺序，与原确认弹窗保持一致 */
  changeOrder?: number;
  /** true=重建索引类；false=即时生效类 */
  rebuild: boolean;
  changeLabelKey: string;
  countValue?: KnowledgeCountValue;
  payload: KnowledgePayloadKind;
  from: KnowledgeFromKind;
}

/** 变更清单：重建索引类与即时生效类分开，供一次确认里说明影响 */
export interface ChangeSummary {
  immediate: string[];
  rebuild: string[];
}

export interface KnowledgeOption<T = string> {
  label: string;
  value: T;
}
