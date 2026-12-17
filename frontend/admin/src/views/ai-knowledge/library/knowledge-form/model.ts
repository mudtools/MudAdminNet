import type { AiKnowledge, AiKnowledgePayload } from '@/api/ai/knowledge/model';

import type {
  ChangeSummary,
  KnowledgeCountValue,
  KnowledgeFieldDescriptor,
  KnowledgeFocusGroup,
} from './types';

import { KNOWLEDGE_FIELDS } from './fields';

export type KnowledgeTranslator = (
  key: string,
  params?: Record<string, unknown>,
) => string;

const FIELDS_WITH_COUNT = KNOWLEDGE_FIELDS.filter(
  (
    field,
  ): field is KnowledgeFieldDescriptor & { countValue: KnowledgeCountValue } =>
    field.countValue !== undefined,
);

/** 校验错误聚焦使用的折叠分组映射，由字段表派生 */
export const FOCUS_GROUP_BY_FIELD: Record<string, KnowledgeFocusGroup> =
  Object.fromEntries(
    KNOWLEDGE_FIELDS.filter((field) => field.area !== 'basic').map((field) => [
      field.key,
      field.area,
    ]),
  ) as Record<string, KnowledgeFocusGroup>;

/** 载荷/记录接口无索引签名，统一经 unknown 转一层再按字段名读写 */
function asRecord(source: object): Record<string, unknown> {
  return source as unknown as Record<string, unknown>;
}

function readSource(source: object, key: string): unknown {
  return asRecord(source)[key];
}

function applyFrom(
  record: AiKnowledge,
  field: KnowledgeFieldDescriptor,
): unknown {
  const value = readSource(record, field.key as string);
  if (field.from === 'raw') {
    return value;
  }
  if (field.from === 'falseFallback') {
    return (value as boolean | null | undefined) ?? false;
  }
  return value ?? null;
}

/** 新增表单默认值：整组高级项保持 null / false（= 沿用全局） */
export function createDefaults(): AiKnowledgePayload {
  const data = {} as AiKnowledgePayload;
  const target = asRecord(data);
  for (const field of KNOWLEDGE_FIELDS) {
    target[field.key as string] = field.defaultValue;
  }
  return data;
}

/** 编辑态回填：资产字段原样带出，未配置的高级项保持 null（=沿用全局） */
export function fromRecord(record: AiKnowledge): AiKnowledgePayload {
  const data = {} as AiKnowledgePayload;
  const target = asRecord(data);
  for (const field of KNOWLEDGE_FIELDS) {
    target[field.key as string] = applyFrom(record, field);
  }
  return data;
}

function normalizePayload(
  field: KnowledgeFieldDescriptor,
  value: unknown,
): unknown {
  switch (field.payload) {
    case 'emptyToNull':
      return value || null;
    case 'falseBoolean':
      return value ?? false;
    case 'nullableBoolean':
    case 'nullableNumber':
    case 'nullableString':
      return value ?? null;
    case 'raw':
      return value;
    case 'trimmedOrNull':
      return typeof value === 'string' && value.trim() ? value.trim() : null;
    case 'trimmedText':
      return typeof value === 'string'
        ? value.trim()
        : String(value ?? '').trim();
    default:
      return value;
  }
}

/** 提交载荷：逐字段归一化，口径由字段表唯一决定 */
export function buildPayload(formData: AiKnowledgePayload): AiKnowledgePayload {
  const payload = {} as AiKnowledgePayload;
  const target = asRecord(payload);
  for (const field of KNOWLEDGE_FIELDS) {
    target[field.key as string] = normalizePayload(
      field,
      readSource(formData, field.key as string),
    );
  }
  return payload;
}

/** 分组内「已自定义」数量：null/空串视为沿用全局，显式 false/0 也算自定义 */
export function countCustomized(values: unknown[]): number {
  return values.filter(
    (value) => value !== null && value !== undefined && value !== '',
  ).length;
}

export function readCountValue(
  value: unknown,
  kind: KnowledgeCountValue,
): unknown {
  if (kind === 'trimmed') {
    return typeof value === 'string' ? value.trim() : value;
  }
  if (kind === 'ifTrueOn') {
    return value ? 'on' : null;
  }
  return value;
}

export function countByArea(
  formData: AiKnowledgePayload,
  area: KnowledgeFocusGroup,
): number {
  return countCustomized(
    FIELDS_WITH_COUNT.filter((field) => field.area === area).map((field) =>
      readCountValue(
        readSource(formData, field.key as string),
        field.countValue,
      ),
    ),
  );
}

/** 一键恢复：把整组高级项退回默认（=沿用全局），避免逐个清空 */
export function restoreArea(
  formData: AiKnowledgePayload,
  area: KnowledgeFocusGroup,
): void {
  const target = asRecord(formData);
  for (const field of KNOWLEDGE_FIELDS) {
    if (field.area === area) {
      target[field.key as string] = field.defaultValue;
    }
  }
}

export function fieldFocusGroup(
  field: string,
): KnowledgeFocusGroup | undefined {
  return FOCUS_GROUP_BY_FIELD[field];
}

/** 空值/布尔归一化后比较，避免 null 与 undefined、「」「 」被误判成改动 */
export function sameValue(left: unknown, right: unknown): boolean {
  // 布尔字段（如排序特征）缺失与 false 等价，否则老数据会凭空多出一条「已改动」
  if (typeof left === 'boolean' || typeof right === 'boolean') {
    return Boolean(left) === Boolean(right);
  }
  const normalize = (value: unknown) => {
    if (value === null || value === undefined) {
      return '';
    }
    return typeof value === 'string' ? value.trim() : String(value);
  };
  return normalize(left) === normalize(right);
}

/**
 * 编辑态的变更清单：重建索引类与即时生效类分开，供一次确认里说明影响。
 * 纯函数，返回已翻译的字段标签。
 */
export function collectChanges(
  record: AiKnowledge | null,
  payload: AiKnowledgePayload,
  t: KnowledgeTranslator,
): ChangeSummary {
  const summary: ChangeSummary = { immediate: [], rebuild: [] };
  if (!record) {
    return summary;
  }
  const nextSource = asRecord(payload);
  const trackedFields = KNOWLEDGE_FIELDS.filter(
    (field) => field.trackChange,
  ).sort((left, right) => (left.changeOrder ?? 0) - (right.changeOrder ?? 0));
  for (const field of trackedFields) {
    const key = field.key as string;
    const previous = applyFrom(record, field);
    if (sameValue(previous, nextSource[key])) {
      continue;
    }
    (field.rebuild ? summary.rebuild : summary.immediate).push(
      t(field.changeLabelKey),
    );
  }
  return summary;
}

export function knowledgeFieldKeys(): (keyof AiKnowledgePayload)[] {
  return KNOWLEDGE_FIELDS.map((field) => field.key);
}
