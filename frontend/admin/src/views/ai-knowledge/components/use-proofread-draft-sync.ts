/**
 * 校对草稿按页缓存与自动保存：1.5s 防抖、单飞串行队列、版本号随保存结果回写。
 * 发布前由抽屉调用 flush()，确保脏页全部落库再发起发布。
 */

import type {
  AiKnowledgeProofreadItem,
  AiKnowledgeProofreadSaveResult,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import type { Ref } from 'vue';

import type { ProofreadEditorState } from './proofread-editor-model';

import { ref } from 'vue';

import {
  aiKnowledgeProofreadSavePage,
  toProofreadSavePayload,
} from '@/api/ai/knowledge';
import { BusinessException } from '@mud/contracts/http';

interface PageEntry {
  baseline: AiKnowledgeProofreadItem[];
  dirty: boolean;
  /** 每次标脏自增：保存返回时版本未变才允许清脏，避免覆盖保存期间的再次编辑 */
  revision: number;
  state: ProofreadEditorState;
}

export interface ProofreadDraftSyncOptions {
  documentId: Ref<ID>;
  /** 读取当前已确认的草稿版本（冲突检测基准） */
  getVersion: () => number;
  knowledgeId: Ref<ID>;
  onSaved?: (
    page: number,
    version: number,
    result?: AiKnowledgeProofreadSaveResult,
  ) => void;
  onSaveFailed?: (error: unknown) => void;
  /** 保存成功后回写最新版本 */
  setVersion: (version: number) => void;
}

export interface ProofreadDraftSync {
  clear: () => void;
  dirtyPages: () => number[];
  /** 丢弃指定页的本地草稿与待保存任务（放弃草稿/恢复机器/冲突重载后调用） */
  forgetPage: (page: number) => void;
  flush: () => Promise<void>;
  markDirty: (page: number) => void;
  rememberPage: (
    page: number,
    state: ProofreadEditorState,
    baseline: AiKnowledgeProofreadItem[],
  ) => void;
  saving: Ref<boolean>;
}

const AutosaveDelayMs = 1500;

/** 版本冲突按后端稳定错误码判定，不依赖错误文案（文案可本地化/改动） */
export function isProofreadVersionConflict(error: unknown): boolean {
  return (
    error instanceof BusinessException &&
    error.errorCode === 'PROOFREAD_VERSION_CONFLICT'
  );
}

type TimerHandle = ReturnType<typeof setTimeout>;

/** 页内草稿行转契约项：锁定块必须原样随提交携带，否则后端重建会丢失其页内顺序与基线比对。 */
function toSaveItems(state: ProofreadEditorState): AiKnowledgeProofreadItem[] {
  return state.items.map((line) => {
    if (line.itemType === 'lockedSection') {
      return {
        bottom: null,
        convertibleTable: line.convertibleTable,
        itemType: 'lockedSection',
        left: null,
        lockedKind: line.lockedKind ?? null,
        modified: false,
        needsReview: false,
        origin: 'baseline',
        originGroupKey: line.originGroupKey,
        originLineIds: [],
        right: null,
        score: null,
        tableLines: null,
        text: '',
        top: null,
      };
    }
    return {
      bottom: line.box?.bottom ?? null,
      convertibleTable: false,
      itemType: 'line',
      left: line.box?.left ?? null,
      lockedKind: null,
      modified: line.modified,
      needsReview: line.needsReview,
      origin: line.origin,
      originGroupKey: line.originGroupKey,
      originLineIds: [...line.originLineIds],
      right: line.box?.right ?? null,
      score: line.score,
      tableLines: null,
      text: line.text,
      top: line.box?.top ?? null,
    };
  });
}

export function useProofreadDraftSync(
  options: ProofreadDraftSyncOptions,
): ProofreadDraftSync {
  const pages = new Map<number, PageEntry>();
  const saving = ref(false);
  const timers = new Map<number, TimerHandle>();
  let queue: Promise<unknown> = Promise.resolve();
  let inFlight = 0;
  let disposed = false;

  function rememberPage(
    page: number,
    state: ProofreadEditorState,
    baseline: AiKnowledgeProofreadItem[],
  ) {
    const existing = pages.get(page);
    pages.set(page, {
      baseline,
      dirty: existing?.dirty ?? false,
      revision: existing?.revision ?? 0,
      state,
    });
  }

  async function savePage(page: number): Promise<boolean> {
    const entry = pages.get(page);
    if (!entry || !entry.dirty) {
      return true;
    }
    const revision = entry.revision;
    try {
      const result = await aiKnowledgeProofreadSavePage(
        options.knowledgeId.value,
        options.documentId.value,
        page,
        toProofreadSavePayload(options.getVersion(), toSaveItems(entry.state)),
      );
      // 卸载或页面已被放弃：旧请求结果不得再回写版本或提示保存成功
      if (disposed || !pages.has(page)) {
        return true;
      }
      const current = pages.get(page);
      // 保存期间再次编辑：保留脏标记并等待下一轮保存，不能用旧请求清脏
      if (current && current.revision === revision) {
        current.dirty = false;
      }
      const version = result?.version ?? options.getVersion();
      options.setVersion(version);
      // 只要仍有其他页未落盘，就不能触发保存成功回调（否则会清掉失败提示）
      if ([...pages.values()].every((item) => !item.dirty)) {
        options.onSaved?.(page, version, result);
      }
      return true;
    } catch (caught) {
      if (!disposed) {
        options.onSaveFailed?.(caught);
      }
      return false;
    }
  }

  function enqueueSave(page: number) {
    inFlight += 1;
    saving.value = true;
    queue = queue
      .then(() => savePage(page))
      .finally(() => {
        inFlight -= 1;
        if (disposed || inFlight === 0) {
          saving.value = false;
        }
      });
  }

  function markDirty(page: number) {
    const entry = pages.get(page);
    if (entry) {
      entry.dirty = true;
      entry.revision += 1;
    }
    const previous = timers.get(page);
    if (previous) {
      clearTimeout(previous);
    }
    timers.set(
      page,
      setTimeout(() => {
        timers.delete(page);
        enqueueSave(page);
      }, AutosaveDelayMs),
    );
  }

  function forgetPage(page: number) {
    const handle = timers.get(page);
    if (handle) {
      clearTimeout(handle);
      timers.delete(page);
    }
    pages.delete(page);
  }

  async function flush() {
    for (const handle of timers.values()) {
      clearTimeout(handle);
    }
    timers.clear();
    const pending = [...pages.entries()]
      .filter(([, entry]) => entry.dirty)
      .map(([page]) => page);
    for (const page of pending) {
      enqueueSave(page);
    }
    await queue;
  }

  function clear() {
    disposed = true;
    for (const handle of timers.values()) {
      clearTimeout(handle);
    }
    timers.clear();
    pages.clear();
    inFlight = 0;
    saving.value = false;
  }

  return {
    clear,
    dirtyPages: () =>
      [...pages.entries()]
        .filter(([, entry]) => entry.dirty)
        .map(([page]) => page),
    flush,
    forgetPage,
    markDirty,
    rememberPage,
    saving,
  };
}
