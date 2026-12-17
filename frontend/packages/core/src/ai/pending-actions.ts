import type {
  AiPendingAction,
  AiWorkflowCompleteDetails,
  AiWorkflowStartDetails,
} from '@mud/contracts/ai';

/** 提案卡片核对行：字段名 + 原话出处（可空）+ 提取值 */
export interface AiPendingActionRow {
  field: string;
  quote: string;
  value: string;
}

/**
 * 发起流程详情解析：损坏时返回 null，由调用方按“无要素行”降级。
 * 只服务 pendingStartRows，模块内部使用、不对外导出。
 */
function pendingStartDetails(
  action: AiPendingAction,
): AiWorkflowStartDetails | null {
  if (!action.detailsJson) {
    return null;
  }
  try {
    return JSON.parse(action.detailsJson) as AiWorkflowStartDetails;
  } catch {
    return null;
  }
}

/** 审批详情解析（与发起共用同一容错口径） */
export function pendingCompleteDetails(
  action: AiPendingAction,
): AiWorkflowCompleteDetails | null {
  if (!action.detailsJson) {
    return null;
  }
  try {
    return JSON.parse(action.detailsJson) as AiWorkflowCompleteDetails;
  } catch {
    return null;
  }
}

/** 值展示格式化：空值占位符统一为破折号，对象走 JSON 快照 */
export function formatPendingValue(value: unknown): string {
  if (value === null || value === undefined) {
    return '—';
  }
  if (typeof value === 'string') {
    return value;
  }
  if (typeof value === 'number' || typeof value === 'boolean') {
    return String(value);
  }
  try {
    return JSON.stringify(value);
  } catch {
    return String(value);
  }
}

/**
 * 发起流程卡片：原话 → 提取值对照行。
 * 先按服务端声明的出处顺序排列，再补未声明出处的变量，保证核对顺序稳定。
 */
export function pendingStartRows(
  action: AiPendingAction,
): AiPendingActionRow[] {
  const details = pendingStartDetails(action);
  if (!details) {
    return [];
  }
  const rows: AiPendingActionRow[] = [];
  const seen = new Set<string>();
  for (const source of details.variableSources ?? []) {
    seen.add(source.field);
    rows.push({
      field: source.field,
      quote: source.quote,
      value: formatPendingValue(details.variables?.[source.field]),
    });
  }
  for (const [field, value] of Object.entries(details.variables ?? {})) {
    if (!seen.has(field)) {
      rows.push({ field, quote: '', value: formatPendingValue(value) });
    }
  }
  return rows;
}

/** 审批卡片：动作、意见、目标节点（无值不占位） */
export function pendingCompleteRows(
  action: AiPendingAction,
): AiPendingActionRow[] {
  const details = pendingCompleteDetails(action);
  if (!details) {
    return [];
  }
  const rows: AiPendingActionRow[] = [
    { field: '动作', quote: '', value: details.actionLabel || details.action },
  ];
  if (details.comment) {
    rows.push({ field: '意见', quote: '', value: details.comment });
  }
  if (details.targetNode) {
    rows.push({ field: '下一节点', quote: '', value: details.targetNode });
  }
  return rows;
}
