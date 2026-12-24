import type { ID } from '@mud/contracts';
import type { AiPendingAction } from '@mud/contracts/ai';
import type { AiPendingActionRow } from '@mud/core/ai';

import type { AiChatRuntime } from './use-ai-runtime';

import { Dialog, showToast } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import { errorMessage } from '@/utils/errors';
import { pendingCompleteRows, pendingStartRows } from '@mud/core/ai';

/** 路由跳转能力（只用到 push，避免依赖具体路由库类型） */
export interface AiRouterLike {
  push(to: string | { name: string; query: Record<string, string> }): unknown;
}

/** AI 提案（工作流发起/审批、文档生成）的展示与确认；编排挂起走恢复端点。 */
export interface AiPendingActionsDeps {
  network?: { online: boolean };
}

/** 卡片按钮文案：填表提交、审批批准，其余沿用既有提案文案。 */
function pendingConfirmLabel(action: AiPendingAction) {
  const kind = action.actionKind ?? 'document';
  if (action.runId != null && kind === 'user_fillup') {
    return t('pages.app.ai.pending.submitFillUp');
  }
  if (
    action.runId != null &&
    (kind === 'approval' || kind === 'tool_approval')
  ) {
    return t('pages.app.ai.pending.approve');
  }
  if (kind === 'workflow_start') {
    return t('pages.app.ai.pending.confirmStart');
  }
  if (kind === 'workflow_complete') {
    return t('pages.app.ai.pending.confirmComplete');
  }
  return action.format === 'xlsx'
    ? t('pages.app.ai.pending.confirmExcel')
    : t('pages.app.ai.pending.confirmWord');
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
    const kind = pendingActionKind(action);
    if (action.runId != null) {
      // 编排挂起的表单/审批卡片自渲染标题摘要，不复用 config 链路的行映射
      return [];
    }
    return kind === 'workflow_complete'
      ? pendingCompleteRows(action)
      : pendingStartRows(action);
  }

  async function confirmPending(payload?: Record<string, unknown>) {
    const action = chat.pendingAction.value;
    if (!action) {
      return;
    }
    const kind = pendingActionKind(action);
    try {
      // 编排挂起（runId 非空）：卡片已渲染表单/审批动作，统一走恢复端点（FR-B.2/B.3）
      if (action.runId != null) {
        const result = await chat.submitWaitingAction(
          payload ?? { approved: true },
        );
        if (result === null) {
          return;
        }
        showToast({
          message:
            result.message ||
            (result.success
              ? t('pages.app.ai.pending.completed')
              : t('pages.app.ai.pending.failed')),
          type: result.success ? 'success' : 'fail',
        });
        return;
      }
      const result = await chat.confirmPendingAction();
      if (result === null) {
        return;
      }
      if (!result.success) {
        showToast({
          message: result.message || t('pages.app.ai.pending.failed'),
          type: 'fail',
        });
        return;
      }
      if (kind === 'document' && result.billCode) {
        await askOpenDocument(
          result.billCode,
          t('pages.app.ai.pending.documentGenerated'),
        );
        return;
      }
      showToast({
        message: result.message || t('pages.app.ai.pending.completed'),
        type: 'success',
      });
    } catch (caught) {
      showToast({
        message: errorMessage(caught, deps.network?.online ?? true),
        type: 'fail',
      });
    }
  }

  async function cancelPending() {
    const action = chat.pendingAction.value;
    try {
      if (action?.runId != null) {
        // 编排挂起无独立取消端点：填表类仅本地收起；审批类提交驳回结论继续运行
        if (action.actionKind !== 'user_fillup') {
          await chat.submitWaitingAction({ approved: false });
        } else {
          await chat.cancelPendingAction();
        }
        showToast({ message: t('pages.app.ai.pending.cancelled') });
        return;
      }
      await chat.cancelPendingAction();
      showToast({ message: t('pages.app.ai.pending.cancelled') });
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
        cancelButtonText: t('pages.app.ai.pending.stayInChat'),
        confirmButtonText: t('pages.app.ai.pending.viewDocument'),
        message: t('pages.app.ai.pending.openDocumentQuestion'),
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
