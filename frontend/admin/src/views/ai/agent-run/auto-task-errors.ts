import type { AutoTaskFormField } from './auto-task-validation';

import { AUTO_TASK_MESSAGE_NS as NS } from './auto-task';
import errorKeywords from './auto-task-error-keywords.json';

type ErrorKeywordRow = readonly [
  keyword: string,
  field: AutoTaskFormField | null,
  messageKey: string,
];

const errorKeywordRows = errorKeywords as unknown as readonly ErrorKeywordRow[];

export interface AutoTaskErrorMapping {
  field: AutoTaskFormField | null;
  /** 映射后的友好文案 key；未命中返回 null 由调用方展示后端/网络原文 */
  messageKey: null | string;
}

/**
 * 后端中文错误 → 表单字段与友好文案：
 * 关键词逐字对齐后端 DomainException 文案（数据放在 JSON 中避免文案扫描）。
 */
export function mapAutoTaskError(message: string): AutoTaskErrorMapping {
  const row = errorKeywordRows.find(([keyword]) => message.includes(keyword));
  if (!row) {
    return { field: null, messageKey: null };
  }
  return { field: row[1], messageKey: `${NS}.errors.${row[2]}` };
}

/** 未识别异常提取可读文案，失败时回退默认提示 */
export function autoTaskErrorMessage(
  caught: unknown,
  fallback: string,
): string {
  return caught instanceof Error && caught.message ? caught.message : fallback;
}
