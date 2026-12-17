import type { ID } from '@mud/contracts';
import type { AiPendingAction } from '@mud/contracts/ai';
import type { AiPendingActionRow } from '@mud/core/ai';

import type { AiChatRuntime } from './use-ai-runtime';

import { Dialog, showToast } from '@/adapters/mobile-ui';
import { errorMessage } from '@/utils/errors';
import { pendingCompleteRows, pendingStartRows } from '@mud/core/ai';

/** 路由跳转能力（只用到 push，避免依赖具体路由库类型） */
export interface AiRouterLike {
  push(to: string | { name: string; query: Record<string, string> }): unknown;
}

/** AI 提案（工作流发起/审批、文档生成）的展示与确认。 */
export interface AiPendingActionsDeps {
  network?: { online: boolean };
}

export function useAiPendingActions(
  chat: AiChatRuntime,
  router: AiRouterLike,
  deps: AiPendingActionsDeps = {},
) {
  function pendingActionKind(action: AiPendingAction) {
    return action.actionKind ?? 'document';
  }

  /** 按提案种类选择核对行：发起流程走原话对照，待办审批走动作要素。 */
  function pendingRows(action: AiPendingAction): AiPendingActionRow[] {
    return pendingActionKind(action) === 'workflow_complete'
      ? pendingCompleteRows(action)
      : pendingStartRows(action);
  }

  function pendingConfirmLabel(action: AiPendingAction) {
    const kind = pendingActionKind(action);
    if (kind === 'workflow_start') {
      return '确认发起';
    }
    if (kind === 'workflow_complete') {
      return '确认办理';
    }
    return action.format === 'xlsx' ? '确认生成 Excel' : '确认生成 Word';
  }

  /** AI 提案：模型只提议，用户确认后由服务端执行；按种类展示结果。 */
  async function confirmPending() {
    const action = chat.pendingAction.value;
    if (!action) {
      return;
    }
    const kind = pendingActionKind(action);
    try {
      const result = await chat.confirmPendingAction();
      if (result === null) {
        return;
      }
      if (!result.success) {
        showToast({ message: result.message || '执行失败', type: 'fail' });
        return;
      }
      if (kind === 'document' && result.billCode) {
        await askOpenDocument(result.billCode, '文档已生成');
        return;
      }
      showToast({ message: result.message || '已完成', type: 'success' });
    } catch (caught) {
      showToast({
        message: errorMessage(caught, deps.network?.online ?? true),
        type: 'fail',
      });
    }
  }

  async function cancelPending() {
    try {
      await chat.cancelPendingAction();
      showToast({ message: '已取消生成' });
    } catch (caught) {
      showToast({
        message: errorMessage(caught, deps.network?.online ?? true),
        type: 'fail',
      });
    }
  }

  /** 文档生成成功后的「查看文档」动作（提案确认与保存共用） */
  async function askOpenDocument(documentId: ID, title: string) {
    try {
      await Dialog.confirm({
        cancelButtonText: '留在对话',
        confirmButtonText: '查看文档',
        message: '是否立即查看生成的文档？',
        title,
      });
    } catch {
      return;
    }
    void router.push(`/documents/${documentId}`);
  }

  return {
    pendingActionKind,
    pendingRows,
    pendingConfirmLabel,
    confirmPending,
    cancelPending,
    askOpenDocument,
  };
}
