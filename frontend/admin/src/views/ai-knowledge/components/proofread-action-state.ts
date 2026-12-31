import type { AiKnowledgeProofreadWorkspace } from '@/api/ai/knowledge/model';

type Translate = (key: string, params?: Record<string, unknown>) => string;

export interface ProofreadStatusTag {
  color: string;
  key: string;
}

/** 抽屉顶部校对状态徽章：失败 > 同步中 > 已生效 > 草稿 */
export function resolveProofreadStatusTag(
  workspace: AiKnowledgeProofreadWorkspace | null,
): null | ProofreadStatusTag {
  const target = workspace;
  if (!target) {
    return null;
  }
  if (target.proofreadSyncStatus === 'failed') {
    return { color: 'red', key: 'pages.ai.knowledge.proofread.syncFailed' };
  }
  if (
    target.hasActiveProofread ||
    target.proofreadSyncStatus === 'pending' ||
    target.proofreadSyncStatus === 'processing' ||
    target.proofreadSyncStatus === 'syncing'
  ) {
    return { color: 'blue', key: 'pages.ai.knowledge.proofread.syncPending' };
  }
  if (target.proofreadStatus === 'active') {
    return {
      color: 'green',
      key: 'pages.ai.knowledge.proofread.activeApplied',
    };
  }
  if (target.proofreadStatus === 'draft') {
    return {
      color: 'orange',
      key: 'pages.ai.knowledge.proofread.draftUnpublished',
    };
  }
  return null;
}

export interface ProofreadActionState {
  discardDisabled: boolean;
  publishDisabled: boolean;
  restoreDisabled: boolean;
  syncFailed: boolean;
  syncFailedMessage: string;
}

/** 底栏动作可用性与同步失败提示：草稿与已生效版本一致且无本地编辑时禁用发布 */
export function resolveProofreadActionState(input: {
  hasLocalEdits: boolean;
  loading: boolean;
  publishing: boolean;
  t: Translate;
  workspace: AiKnowledgeProofreadWorkspace | null;
}): ProofreadActionState {
  const { hasLocalEdits, loading, publishing, t, workspace } = input;
  const hasChanges = Boolean(workspace?.hasUnpublishedDraft) || hasLocalEdits;
  return {
    discardDisabled: loading || !workspace || !hasChanges,
    publishDisabled:
      publishing ||
      !workspace ||
      workspace.hasActiveProofread ||
      !hasChanges,
    restoreDisabled:
      loading ||
      !workspace ||
      (workspace.proofreadStatus === 'none' &&
        !hasChanges &&
        !workspace.hasActiveProofread),
    syncFailed: workspace?.proofreadSyncStatus === 'failed',
    syncFailedMessage: workspace?.proofreadSyncError
      ? t('pages.ai.knowledge.proofread.syncFailedTip', {
          error: workspace.proofreadSyncError,
        })
      : t('pages.ai.knowledge.proofread.statusFailed'),
  };
}
