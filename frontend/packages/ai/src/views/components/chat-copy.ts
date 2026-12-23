import type { AiChatCitation } from '@mud/contracts/ai';

import { onBeforeUnmount, ref } from 'vue';

import { buildCitationCopyText } from '@mud/core/ai';

import { copyText } from '../clipboard';

export interface ChatCopyDeps {
  /** 当前气泡正文 */
  content: () => string;
  /** 当前气泡引用（用于「复制引用」） */
  citations: () => AiChatCitation[] | null | undefined;
  /** 复制引用后关闭面板（菜单先关闭，与 FR-7 一致） */
  onClosePanels: () => void;
}

/** 复制正文 / 复制引用：成功短暂显示「已复制」，1.5s 后自动恢复 */
export function useChatCopy(deps: ChatCopyDeps) {
  const copied = ref(false);
  const copyFailed = ref(false);
  let copyTimer: ReturnType<typeof setTimeout> | undefined;

  async function copyContent() {
    try {
      await copyText(deps.content());
      copied.value = true;
      copyFailed.value = false;
    } catch {
      copied.value = false;
      copyFailed.value = true;
    }
    if (copyTimer !== undefined) {
      clearTimeout(copyTimer);
    }
    copyTimer = setTimeout(() => {
      copied.value = false;
      copyFailed.value = false;
    }, 1500);
  }

  async function copyCitations() {
    // 复制引用不改变反馈态，失败静默
    try {
      await copyText(buildCitationCopyText(deps.citations()));
    } catch {
      /* 由各动作自身既有逻辑提示 */
    }
    deps.onClosePanels();
  }

  onBeforeUnmount(() => {
    if (copyTimer !== undefined) {
      clearTimeout(copyTimer);
    }
  });

  return { copied, copyFailed, copyContent, copyCitations };
}
