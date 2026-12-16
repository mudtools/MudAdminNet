import type {
  AiKnowledgeOpsStatus,
  AiKnowledgeOpsSummary,
} from '@/api/ai/knowledge/model';

import { computed, ref } from 'vue';

import {
  aiKnowledgeOpsStatus,
  aiKnowledgeOpsSummary,
} from '@/api/ai/knowledge';
import { useI18n } from '@mud/ui/locales';
import { message } from 'antdv-next';

import { resolveStatusGroups } from '../data';

type Translate = (key: string, params?: Record<string, unknown>) => string;

export type SummaryChipColor = 'blue' | 'default' | 'green' | 'red';

export interface SummaryChip {
  action: 'filterFailed' | 'openDeadLetters' | null;
  color: SummaryChipColor;
  icon: string;
  key: string;
  labelKey: string;
  tip?: string;
  value: number;
}

function chipColor(
  active: boolean,
  tone: Exclude<SummaryChipColor, 'default'>,
): SummaryChipColor {
  return active ? tone : 'default';
}

/** 顶部汇总计数与运行期诊断：纯读取，不触发列表查询 */
export function useOpsSummary(deps: { hasReprocessAccess: boolean }) {
  const { t } = useI18n() as unknown as { t: Translate };
  const { hasReprocessAccess } = deps;

  const summary = ref<AiKnowledgeOpsSummary | null>(null);
  const status = ref<AiKnowledgeOpsStatus | null>(null);

  const statusGroups = computed(() =>
    status.value ? resolveStatusGroups(status.value, t) : [],
  );

  const summaryChips = computed<SummaryChip[]>(() => {
    const snapshot = summary.value;
    if (!snapshot) {
      return [];
    }
    const failed = snapshot.failed + snapshot.vectorFailed;
    const deadLettered = snapshot.deadLettered;
    return [
      {
        action: null,
        color: chipColor(snapshot.pending + snapshot.processing > 0, 'blue'),
        icon: 'icon-[lucide--clock]',
        key: 'inProgress',
        labelKey: 'opsCountInProgress',
        tip: t('pages.ai.knowledge.opsProgressTip', {
          pending: snapshot.pending,
          processing: snapshot.processing,
        }),
        value: snapshot.pending + snapshot.processing,
      },
      {
        action: null,
        color: chipColor(
          snapshot.vectorPending + snapshot.vectorSyncing > 0,
          'blue',
        ),
        icon: 'icon-[lucide--send]',
        key: 'syncing',
        labelKey: 'opsCountSyncing',
        tip: t('pages.ai.knowledge.opsSyncingTip', {
          vectorPending: snapshot.vectorPending,
          vectorSyncing: snapshot.vectorSyncing,
        }),
        value: snapshot.vectorPending + snapshot.vectorSyncing,
      },
      {
        action: null,
        color: chipColor(snapshot.ready > 0, 'green'),
        icon: 'icon-[lucide--circle-check]',
        key: 'ready',
        labelKey: 'opsCountReady',
        value: snapshot.ready,
      },
      {
        action: failed > 0 ? 'filterFailed' : null,
        color: chipColor(failed > 0, 'red'),
        icon: 'icon-[lucide--circle-x]',
        key: 'failed',
        labelKey: 'opsCountFailed',
        tip: t('pages.ai.knowledge.opsFailedTip', {
          failed: snapshot.failed,
          vectorFailed: snapshot.vectorFailed,
        }),
        value: failed,
      },
      {
        action:
          deadLettered > 0 && hasReprocessAccess ? 'openDeadLetters' : null,
        color: chipColor(deadLettered > 0, 'red'),
        icon: 'icon-[lucide--inbox]',
        key: 'deadLettered',
        labelKey: 'opsDeadLettered',
        value: deadLettered,
      },
    ];
  });

  async function loadSummary() {
    try {
      summary.value = await aiKnowledgeOpsSummary();
    } catch {
      // 轮询期失败保留上一次值；仅首次加载失败才提示，避免 5s 轮询刷屏。
      if (!summary.value) {
        message.error(t('pages.ai.knowledge.opsSummaryLoadFailed'));
      }
    }
  }

  async function loadStatus() {
    try {
      status.value = await aiKnowledgeOpsStatus();
    } catch {
      // 诊断接口异常不阻断主列表。
    }
  }

  return {
    loadStatus,
    loadSummary,
    status,
    statusGroups,
    summary,
    summaryChips,
  };
}

export type OpsSummary = ReturnType<typeof useOpsSummary>;
