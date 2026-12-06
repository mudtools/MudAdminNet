/**
 * 消息区状态条的数据装配（PRD-08 §6.3）。
 *
 * 错误 > 一次性提示 > 处理阶段的优先级只在这里定义一次，
 * 视图只负责渲染与展开/关闭，避免多个横幅各自判断。
 */
export type ChatStatusTone = 'error' | 'info' | 'phase';

export interface ChatStatusEntry {
  key: string;
  text: string;
  tone: ChatStatusTone;
}

export interface ChatStatusInput {
  error?: string;
  notice?: string;
  phases: string[];
  streaming: boolean;
}

/** 按优先级合并去重：同一文案只保留在最高优先级的位置。 */
export function buildStatusEntries(input: ChatStatusInput): ChatStatusEntry[] {
  const entries: ChatStatusEntry[] = [];
  const seen = new Set<string>();

  const push = (text: string, tone: ChatStatusTone, key: string) => {
    const value = text.trim();
    if (!value || seen.has(value)) {
      return;
    }
    seen.add(value);
    entries.push({ key, text: value, tone });
  };

  push(input.error ?? '', 'error', 'error');
  push(input.notice ?? '', 'info', 'notice');
  (input.phases ?? []).forEach((phase, index) => {
    push(phase, 'phase', `phase-${index}`);
  });

  if (entries.length === 0 && input.streaming) {
    entries.push({ key: 'streaming', text: '正在处理…', tone: 'phase' });
  }

  return entries;
}
