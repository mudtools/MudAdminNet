import type { MaybeRefOrGetter } from 'vue';

import type { StartableDefinition } from '../../../core/index.js';

import { onBeforeUnmount, ref, toValue } from 'vue';

import { message } from 'antdv-next';

export interface StartDraft {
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

/** 草稿是否过期：只按表单精确版本判定；流程元数据变更不影响表单结构，不单独拦截。 */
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

export interface UseStartDraftOptions {
  /** 用户确认按当前版本恢复草稿时，由页面写回标题与表单初始值 */
  applyDraft: (draft: StartDraft) => void;
  definition: MaybeRefOrGetter<null | StartableDefinition | undefined>;
  formData: () => Record<string, unknown>;
  formVersionId: MaybeRefOrGetter<string>;
  hasSuccess: MaybeRefOrGetter<boolean>;
  /** 详情到位但本地无草稿时，由页面重置为全新表单 */
  onNoDraft: () => void;
  storageNamespace: MaybeRefOrGetter<string>;
  title: MaybeRefOrGetter<string>;
}

/** 本地草稿状态机：输入防抖自动保存、离开前落盘、恢复确认与版本失配提示。 */
export function useStartDraft(options: UseStartDraftOptions) {
  const draft = ref<StartDraft>();
  const draftOpen = ref(false);
  const draftStale = ref(false);
  const draftMode = ref<'confirm' | 'prompt'>('prompt');
  let dirty = false;
  let draftTimer: ReturnType<typeof setTimeout> | undefined;

  function draftKey(): string {
    const item = toValue(options.definition);
    const namespace = toValue(options.storageNamespace).trim() || 'workflow';
    return item ? startDraftKey(namespace, item) : '';
  }

  function clearDraftTimer() {
    if (draftTimer) {
      clearTimeout(draftTimer);
      draftTimer = undefined;
    }
  }

  function saveDraft(): boolean {
    clearDraftTimer();
    const versionId = toValue(options.formVersionId);
    if (
      !dirty ||
      toValue(options.hasSuccess) ||
      !toValue(options.definition) ||
      !versionId
    ) {
      return false;
    }
    writeStartDraft(draftKey(), {
      title: toValue(options.title),
      formData: options.formData(),
      updatedAt: Date.now(),
      formVersionId: versionId,
    });
    dirty = false;
    return true;
  }

  function saveDraftNow() {
    if (!toValue(options.definition) || toValue(options.hasSuccess)) return;
    dirty = true;
    if (saveDraft()) {
      message.success('草稿已保存');
      return;
    }
    message.warning('表单尚未加载完成，暂无法保存草稿');
  }

  function markDirty() {
    dirty = true;
    clearDraftTimer();
    draftTimer = setTimeout(saveDraft, 400);
  }

  function discardDraft() {
    dirty = false;
    clearDraftTimer();
    draft.value = undefined;
    draftStale.value = false;
    draftMode.value = 'prompt';
    if (toValue(options.definition)) removeStartDraft(draftKey());
    draftOpen.value = false;
  }

  /** 详情到位后判定草稿：版本失配只提示，不阻止继续填写。 */
  function inspectDraft() {
    const versionId = toValue(options.formVersionId);
    draft.value = undefined;
    draftStale.value = false;
    draftMode.value = 'prompt';
    draftOpen.value = false;
    if (!toValue(options.definition) || !versionId) return;
    const stored = readStartDraft(draftKey());
    if (!stored) {
      options.onNoDraft();
      return;
    }
    draft.value = stored;
    draftStale.value = isStartDraftStale(stored, versionId);
    draftOpen.value = true;
  }

  function continueDraft() {
    // 旧版本草稿不静默恢复：先进入确认模式，由用户选择按新版本继续或清空重填
    if (draftStale.value && draftMode.value === 'prompt') {
      draftMode.value = 'confirm';
      return;
    }
    const stored = draft.value;
    draftOpen.value = false;
    draftMode.value = 'prompt';
    draft.value = undefined;
    draftStale.value = false;
    if (!stored) return;
    options.applyDraft(stored);
  }

  /** 页面重置为全新表单时丢弃未落盘的防抖任务、脏标记与草稿提示态 */
  function resetDraftState() {
    clearDraftTimer();
    dirty = false;
    draft.value = undefined;
    draftStale.value = false;
    draftMode.value = 'prompt';
    draftOpen.value = false;
  }

  onBeforeUnmount(() => {
    clearDraftTimer();
    saveDraft();
  });

  return {
    continueDraft,
    discardDraft,
    draft,
    draftMode,
    draftOpen,
    draftStale,
    inspectDraft,
    markDirty,
    resetDraftState,
    saveDraft,
    saveDraftNow,
  };
}
