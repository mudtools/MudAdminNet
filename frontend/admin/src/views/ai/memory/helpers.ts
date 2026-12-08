import type { AiMemoryItem, AiMemoryType } from '@mud/contracts/ai';
import type { Dayjs } from 'dayjs';

import { dateCell, toIsoString } from '@mud/foundation';

/** 治理页记忆三态（与后端派生字段同源语义）。 */
export type MemoryStatus = 'active' | 'disabled' | 'expired';

/** 表单模型（expireTime 绑定 Dayjs，提交时转 UTC ISO）。 */
export interface MemoryFormModel {
  content: string;
  expireTime: Dayjs | null;
  importance: number;
  keywords: string;
  memoryType: AiMemoryType;
}

const TYPE_LABEL_KEYS: Record<AiMemoryType, string> = {
  fact: 'pages.ai.memory.typeFact',
  other: 'pages.ai.memory.typeOther',
  preference: 'pages.ai.memory.typePreference',
  task: 'pages.ai.memory.typeTask',
};

const STATUS_META: Record<MemoryStatus, { color: string; labelKey: string }> = {
  active: { color: 'green', labelKey: 'pages.ai.memory.statusActive' },
  disabled: { color: 'default', labelKey: 'pages.ai.memory.statusDisabled' },
  expired: { color: 'orange', labelKey: 'pages.ai.memory.statusExpired' },
};

type StatusRow = Pick<AiMemoryItem, 'isEnabled' | 'isExpired' | 'status'>;

/** 记忆类型 → i18n 键（未知类型回落"其他"）。 */
export function memoryTypeLabelKey(type: AiMemoryType): string {
  return TYPE_LABEL_KEYS[type] ?? 'pages.ai.memory.typeOther';
}

/**
 * 解析记忆三态：优先用后端派生字段；缺失时以 status（"0"=正常）兜底，
 * 避免旧响应/降级时把停用项误判为有效。
 */
export function resolveMemoryStatus(row: StatusRow): MemoryStatus {
  const enabled = row.isEnabled ?? row.status === '0';
  if (!enabled) {
    return 'disabled';
  }
  return row.isExpired ? 'expired' : 'active';
}

/** 状态 Tag 元数据（颜色 + i18n 键）。 */
export function memoryStatusMeta(row: StatusRow) {
  const status = resolveMemoryStatus(row);
  return { status, ...STATUS_META[status] };
}

/** 过期时间展示：空回落"长期"，否则格式化。 */
export function formatExpireTime(
  expireTime: null | string | undefined,
  longTerm: string,
): string {
  return expireTime ? dateCell({ cellValue: expireTime }) : longTerm;
}

/** 通用时间展示（更新时间等）。 */
export function formatDateTimeValue(value: null | string | undefined): string {
  return value ? dateCell({ cellValue: value }) : '';
}

/** 过期时间必须晚于当前（空=长期有效，视为合法）。 */
export function isExpireTimeInFuture(expireTime: Dayjs | null): boolean {
  return !expireTime || expireTime.isAfter(undefined);
}

/** 新增 payload：trim、空串归一 null、时间转 UTC ISO。 */
export function buildCreatePayload(form: MemoryFormModel) {
  return {
    content: form.content.trim(),
    expireTime: toIsoString(form.expireTime ?? undefined) ?? null,
    importance: form.importance,
    keywords: form.keywords.trim() || null,
    memoryType: form.memoryType,
  };
}

/** 更正 payload：类型不可改，故不含 memoryType。 */
export function buildUpdatePayload(form: MemoryFormModel) {
  return {
    content: form.content.trim(),
    expireTime: toIsoString(form.expireTime ?? undefined) ?? null,
    importance: form.importance,
    keywords: form.keywords.trim() || null,
  };
}
