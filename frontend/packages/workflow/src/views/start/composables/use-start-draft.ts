import type { StartableDefinition } from '../../../core/index.js';

export interface StartDraft {
  designRevision?: string;
  formData: Record<string, unknown>;
  /** 草稿写入时的表单精确版本；失配时提示「旧版本表单」。 */
  formVersionId?: string;
  title: string;
  updatedAt: number;
}

export function startDraftKey(
  namespace: string,
  item: Pick<StartableDefinition, 'definitionId' | 'formId'>,
): string {
  return `${namespace.trim() || 'workflow'}:start:draft:${item.definitionId}:${item.formId ?? ''}`;
}

function storage(): null | Storage {
  try {
    return globalThis.localStorage ?? null;
  } catch {
    return null;
  }
}

export function readStartDraft(key: string): StartDraft | undefined {
  const raw = storage()?.getItem(key);
  if (!raw) return undefined;
  try {
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      return undefined;
    }
    const record = parsed as Record<string, unknown>;
    const formData = record.formData;
    return {
      title: typeof record.title === 'string' ? record.title : '',
      formData:
        formData && typeof formData === 'object' && !Array.isArray(formData)
          ? (formData as Record<string, unknown>)
          : {},
      updatedAt: Number(record.updatedAt ?? 0) || 0,
      ...(typeof record.formVersionId === 'string'
        ? { formVersionId: record.formVersionId }
        : {}),
      ...(typeof record.designRevision === 'string'
        ? { designRevision: record.designRevision }
        : {}),
    };
  } catch {
    return undefined;
  }
}

export function writeStartDraft(key: string, draft: StartDraft): void {
  try {
    storage()?.setItem(key, JSON.stringify(draft));
  } catch {
    // 配额不足或隐私模式：静默降级，不影响发起
  }
}

export function removeStartDraft(key: string): void {
  try {
    storage()?.removeItem(key);
  } catch {
    // 同上
  }
}

/**
 * 草稿是否过期：只按表单精确版本判定。
 * designRevision 变化不拦截——流程元数据变更不一定影响表单结构。
 */
export function isStartDraftStale(
  draft: StartDraft,
  currentFormVersionId?: null | string,
): boolean {
  return Boolean(
    draft.formVersionId &&
    currentFormVersionId &&
    draft.formVersionId !== currentFormVersionId,
  );
}
