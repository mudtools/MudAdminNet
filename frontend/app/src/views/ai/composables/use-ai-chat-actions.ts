import type { useAiSessions } from '@mud/core/ai';

import type { Ref } from 'vue';

import type { useAiAttachments } from './use-ai-attachments';
import type { AiChatRuntime } from './use-ai-runtime';

import { Dialog } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

type SessionsFlow = ReturnType<typeof useAiSessions>;
type AttachmentsFlow = ReturnType<typeof useAiAttachments>;

/** 页面壳持有的本地态与滚动句柄：清会话时统一复位，避免草稿/思考态残留 */
export interface AiChatActionControls {
  draft: Ref<string>;
  ensureOnline: () => boolean;
  invalidateSessionLoad: () => void;
  reasoningToggled: Ref<Record<string, boolean>>;
  scrollToBottom: (force?: boolean) => Promise<void>;
}

/**
 * 会话级操作：编辑重发与清空对话。
 * 两者都直接驱动状态机并刷新会话列表，清空额外需要二次确认与本地态复位。
 */
export function useAiChatActions(
  chat: AiChatRuntime,
  sessions: SessionsFlow,
  attachmentsFlow: AttachmentsFlow,
  controls: AiChatActionControls,
) {
  /** 编辑重发：改写最后一问后由服务端回滚该轮再重新生成 */
  async function handleEditResend(messageId: string, content: string) {
    if (chat.streaming.value || !controls.ensureOnline()) return;
    await chat.editResend(messageId, content);
    void sessions.refresh();
    await controls.scrollToBottom(true);
  }

  /** 清空对话 = 删除服务端会话且不可恢复，必须先二次确认 */
  async function handleClearConversation() {
    if (chat.streaming.value || !controls.ensureOnline()) return;
    try {
      await Dialog.confirm({
        message: t('pages.app.ai.navigation.clearConfirm'),
        title: t('pages.app.ai.navigation.clearTitle'),
      });
    } catch {
      // 用户取消
      return;
    }
    controls.invalidateSessionLoad();
    await chat.clear();
    controls.draft.value = '';
    controls.reasoningToggled.value = {};
    attachmentsFlow.clear();
    void sessions.refresh();
    await controls.scrollToBottom(true);
  }

  return { handleEditResend, handleClearConversation };
}
