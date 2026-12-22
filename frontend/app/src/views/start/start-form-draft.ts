/**
 * 移动端在线表单发起草稿：仅本地保存标题与表单值，不跨设备同步。
 * 存储键口径与共享端一致：`mud:${namespace}:start:draft:${definitionId}:${formId}`。
 */

export interface StartFormDraft {
  designRevision?: string;
  formData: Record<string, unknown>;
  /** 草稿写入时的表单精确版本；失配时提示旧版本。 */
  formVersionId?: string;
  title: string;
  updatedAt: number;
}

export function startFormDraftKey(
  namespace: string,
  definitionId: string,
  formId: string,
): string {
  const ns = namespace.trim() || 'app';
  return `mud:${ns}:start:draft:${definitionId}:${formId}`;
}

function storage(): null | Storage {
  try {
    return globalThis.localStorage ?? null;
  } catch {
    return null;
  }
}

export function readStartFormDraft(key: string): StartFormDraft | undefined {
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
      formData:
        formData && typeof formData === 'object' && !Array.isArray(formData)
          ? (formData as Record<string, unknown>)
          : {},
      title: typeof record.title === 'string' ? record.title : '',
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

export function writeStartFormDraft(key: string, draft: StartFormDraft): void {
  try {
    storage()?.setItem(key, JSON.stringify(draft));
  } catch {
    // 配额不足或隐私模式：静默降级，不影响发起
  }
}

export function removeStartFormDraft(key: string): void {
  try {
    storage()?.removeItem(key);
  } catch {
    // 同上
  }
}

export function isStartFormDraftStale(
  draft: StartFormDraft,
  currentFormVersionId?: null | string,
): boolean {
  return Boolean(
    draft.formVersionId &&
    currentFormVersionId &&
    draft.formVersionId !== currentFormVersionId,
  );
}
