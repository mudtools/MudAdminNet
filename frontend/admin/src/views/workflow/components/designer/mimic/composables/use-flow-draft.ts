/**
 * 本地草稿（localStorage）。
 *
 * 后端没有草稿实体，这里只解决“误关页面/刷新丢改动”；
 * 草稿与撤销栈分离：草稿是最后编辑态，恢复后仍保持 dirty。
 */
export interface FlowDraft {
  savedAt: number;
  snapshot: string;
}

const PREFIX = 'workflow-designer:draft:';

/** 草稿 key：优先定义 id，新建流程用 flowCode，最后回退 new */
export function draftKey(id?: null | string, flowCode?: string): string {
  return `${PREFIX}${id || flowCode || 'new'}`;
}

export function readDraft(key: string): FlowDraft | null {
  try {
    const raw = localStorage.getItem(key);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<FlowDraft>;
    if (typeof parsed?.snapshot !== 'string' || !parsed.snapshot) return null;
    return {
      savedAt: Number(parsed.savedAt) || Date.now(),
      snapshot: parsed.snapshot,
    };
  } catch {
    // 本地存储不可用或内容损坏时按无草稿处理
    return null;
  }
}

export function writeDraft(key: string, snapshot: string): void {
  try {
    localStorage.setItem(
      key,
      JSON.stringify({ savedAt: Date.now(), snapshot } satisfies FlowDraft),
    );
  } catch {
    // 隐私模式/配额不足时静默忽略，不阻断编辑
  }
}

export function clearDraft(key: string): void {
  try {
    localStorage.removeItem(key);
  } catch {
    // 清理失败不影响主流程
  }
}
