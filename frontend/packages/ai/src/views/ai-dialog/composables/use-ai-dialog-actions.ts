import type { AiChatCitation } from '@mud/contracts/ai';

import type { AiConfirmOptions } from '../../types';
import type { AiDialogChat } from '../composable-types';
import type { AiDialogProps } from '../dialog-props';
import type { AiDialogSessionControls } from '../session-controls';

import { ref } from 'vue';

import { message } from 'antdv-next';

/**
 * 操作组合式函数：待办确认/取消、清空、重新生成、编辑重发与引用。
 * 同时持有全视图唯一的 `confirmPlatform`（壳的 provide 也复用它，消除浏览器 confirm 兜底重复）。
 */
export function useAiDialogActions(
  chat: AiDialogChat,
  props: AiDialogProps,
  sessionControls: AiDialogSessionControls,
) {
  const citationOpen = ref(false);
  const activeCitation = ref<AiChatCitation | null>(null);

  /** 平台确认弹窗；缺省用浏览器 confirm（与视图上下文同一兜底） */
  function confirmPlatform(options: AiConfirmOptions): Promise<boolean> {
    return (
      props.platform.confirm?.(options) ??
      Promise.resolve(
        globalThis.confirm(`${options.title}\n\n${options.content}`),
      )
    );
  }

  function handleOpenCitation(citation: AiChatCitation) {
    activeCitation.value = citation;
    citationOpen.value = true;
  }

  /** 引用来源打开：平台未注入能力时静默忽略（引用弹窗自行隐藏入口） */
  function openCitationSource(citation: AiChatCitation) {
    props.platform.openCitationSource?.(citation);
  }

  /**
   * 确认 AI 提案：模型只提议，用户点击后由服务端执行；按提案种类给出结果提示。
   * 编排挂起（runId 非空）走恢复端点，payload 由卡片给出（FR-B.2/B.3）。
   */
  async function handleConfirmPendingAction(payload?: Record<string, unknown>) {
    const action = chat.pendingAction.value;
    const actionKind = action?.actionKind ?? 'document';
    try {
      const result =
        action?.runId !== null && action?.runId !== undefined
          ? await chat.submitWaitingAction(payload ?? { approved: true })
          : await chat.confirmPendingAction();
      if (result === null) {
        return;
      }
      if (!result.success) {
        message.error(result.message || '执行失败');
        return;
      }
      message.success(
        actionKind === 'document' && result.billCode
          ? `已生成文档（ID：${result.billCode}）`
          : result.message || '已完成',
      );
    } catch (caught) {
      message.error(caught instanceof Error ? caught.message : '执行失败');
    }
  }

  /**
   * 取消提案：config 链路仅关闭卡片；编排挂起无独立取消端点——
   * 审批类提交驳回结论继续运行，填表类由本地收起卡片（运行保持挂起可重连恢复）。
   */
  async function handleCancelPendingAction() {
    const action = chat.pendingAction.value;
    if (action?.runId !== null && action?.runId !== undefined) {
      try {
        if (action.actionKind === 'user_fillup') {
          await chat.cancelPendingAction();
          return;
        }
        await chat.submitWaitingAction({ approved: false });
      } catch (caught) {
        message.error(caught instanceof Error ? caught.message : '驳回失败');
      }
      return;
    }
    try {
      await chat.cancelPendingAction();
    } catch (caught) {
      message.error(caught instanceof Error ? caught.message : '取消提案失败');
    }
  }

  /** 清空对话 = 删除服务端会话且不可恢复，必须先二次确认，避免误删历史 */
  async function handleClear() {
    if (
      !(await confirmPlatform({
        title: '清空对话',
        content: props.showSessionSidebar
          ? '清空会同时删除该会话的历史记录，且不可恢复。如果只想开始新对话，请使用「新会话」。是否继续？'
          : '清空会同时删除该会话的历史记录，且不可恢复，是否继续？',
        okText: '清空',
        cancelText: '取消',
        danger: true,
      }))
    ) {
      return;
    }
    sessionControls.invalidateSessionLoad();
    await chat.clear();
    if (props.showSessionSidebar) {
      await sessionControls.refreshSessions();
    }
  }

  async function handleRegenerate() {
    await chat.regenerate();
    sessionControls.refreshSessionsIfVisible();
  }

  async function handleEditResend(id: string, content: string) {
    await chat.editResend(id, content);
    sessionControls.refreshSessionsIfVisible();
  }

  return {
    activeCitation,
    citationOpen,
    confirmPlatform,
    handleCancelPendingAction,
    handleClear,
    handleConfirmPendingAction,
    handleEditResend,
    handleOpenCitation,
    handleRegenerate,
    openCitationSource,
  };
}
