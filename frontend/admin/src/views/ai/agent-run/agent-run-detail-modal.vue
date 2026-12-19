<script setup lang="tsx">
import type {
  AiAgentRunDetails,
  AiAgentRunTrailResult,
} from '@mud/contracts/ai';
import type { DescriptionsProps } from 'antdv-next';

import { computed, ref, watch } from 'vue';

import { aiAgentRunTrail } from '@/api/ai/agent-run';
import { useVbenModal } from '@/components';
import { dictLabel, findDictOption, getDictOptions } from '@/utils/dict';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Collapse,
  CollapsePanel,
  Descriptions,
  Empty,
  Spin,
  Tag,
} from 'antdv-next';

const detail = ref<AiAgentRunDetails>();
const trail = ref<AiAgentRunTrailResult>();
/** 文案与配色取字典，缺项回退状态码 */
type DictOptions = ReturnType<typeof getDictOptions>;

const statusOptions = computed(() =>
  getDictOptions(DictEnum.AI_AGENT_RUN_STATUS),
);
const identityOptions = computed(() =>
  getDictOptions(DictEnum.AI_AGENT_RUN_IDENTITY),
);
const deliveryOptions = computed(() =>
  getDictOptions(DictEnum.AI_AGENT_RUN_DELIVERY),
);
const trailLoading = ref(false);
const trailError = ref('');

const { t } = useI18n() as unknown as {
  t: (key: string) => string;
};

watch(
  detail,
  async (value) => {
    trail.value = undefined;
    trailError.value = '';
    if (!value) {
      return;
    }
    trailLoading.value = true;
    try {
      trail.value = await aiAgentRunTrail(value.id);
    } catch (error) {
      trailError.value = error instanceof Error ? error.message : String(error);
    } finally {
      trailLoading.value = false;
    }
  },
  { immediate: true },
);

const [BasicModal, modalApi] = useVbenModal({
  onOpenChange: (isOpen) => {
    if (!isOpen) {
      return null;
    }
    detail.value = modalApi.getData() as AiAgentRunDetails;
  },
  onClosed() {
    detail.value = undefined;
    trail.value = undefined;
    trailError.value = '';
  },
});

function textOf(options: DictOptions, value?: null | string) {
  if (!value) {
    return '-';
  }
  return dictLabel(options, value);
}

function statusColor(status?: null | string) {
  return findDictOption(statusOptions.value, status)?.listClass ?? 'default';
}

/** 只读展示：Snowflake ID 统一按字符串渲染，避免前端精度丢失 */
function idText(value?: null | number | string) {
  return value === null || value === undefined ? '-' : String(value);
}

function dateTimeText(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

const items = computed<DescriptionsProps['items']>(() => {
  const data = detail.value;
  if (!data) {
    return [];
  }
  return [
    {
      label: t('pages.ai.agentRun.columnRunKey'),
      content: data.runKey,
    },
    {
      label: t('pages.ai.agentRun.detailJob'),
      content: `${data.jobName}（#${idText(data.jobId)}）`,
    },
    {
      label: t('pages.ai.agentRun.columnStatus'),
      content: (
        <Tag color={statusColor(data.status)}>
          {textOf(statusOptions.value, data.status)}
        </Tag>
      ),
    },
    {
      label: t('pages.ai.agentRun.detailIdentity'),
      content: textOf(identityOptions.value, data.runIdentity),
    },
    {
      label: t('pages.ai.agentRun.detailOwner'),
      content: idText(data.ownerUserId),
    },
    {
      label: t('pages.ai.agentRun.detailExecutedBy'),
      content:
        data.executedUserId === 0 || data.executedUserId === '0'
          ? t('pages.ai.agentRun.detailSystemExecutor')
          : idText(data.executedUserId),
    },
    {
      label: t('pages.ai.agentRun.detailSession'),
      content: data.sessionId,
    },
    {
      label: t('pages.ai.agentRun.detailAgent'),
      content:
        data.agentId === null || data.agentId === undefined
          ? '-'
          : data.agentVersionId === null || data.agentVersionId === undefined
            ? `#${idText(data.agentId)}`
            : `#${idText(data.agentId)} / v${idText(data.agentVersionId)}`,
    },
    {
      label: t('pages.ai.agentRun.detailAttempts'),
      content: String(data.attempts),
    },
    {
      label: t('pages.ai.agentRun.columnTurns'),
      content: `${data.usedTurns} / ${data.maxTurns}`,
    },
    {
      label: t('pages.ai.agentRun.columnTokens'),
      content:
        data.budgetTokens > 0
          ? `${data.usedTokens} / ${data.budgetTokens}`
          : `${data.usedTokens} / ${t('pages.ai.agentRun.unlimited')}`,
    },
    {
      label: t('pages.ai.agentRun.detailErrorCode'),
      content: data.errorCode ?? '-',
    },
    {
      label: t('pages.ai.agentRun.detailErrorMessage'),
      content: data.errorMessage ?? '-',
    },
    {
      label: t('pages.ai.agentRun.detailResultSummary'),
      content: data.resultSummary ?? '-',
    },
    {
      label: t('pages.ai.agentRun.columnDelivery'),
      content: textOf(deliveryOptions.value, data.deliveryStatus),
    },
    {
      label: t('pages.ai.agentRun.columnStartedAt'),
      content: dateTimeText(data.startedAt),
    },
    {
      label: t('pages.ai.agentRun.columnFinishedAt'),
      content: dateTimeText(data.finishedAt),
    },
    {
      label: t('pages.ai.agentRun.columnCreateTime'),
      content: dateTimeText(data.createTime),
    },
  ];
});

const trailSections = computed(() => {
  const data = trail.value;
  if (!data) {
    return [];
  }
  return [
    {
      key: 'toolCalls',
      title: t('pages.ai.agentRun.trailToolCalls'),
      empty: t('pages.ai.agentRun.trailEmptyToolCalls'),
      rows: data.toolCalls.map((call, index) => ({
        key: `${call.name}-${index}`,
        label: call.name,
        content: call.resultSummary ?? '-',
        extra:
          call.durationMs === null || call.durationMs === undefined
            ? ''
            : `${call.durationMs} ms`,
      })),
    },
    {
      key: 'turns',
      title: t('pages.ai.agentRun.trailTurns'),
      empty: t('pages.ai.agentRun.trailEmptyTurns'),
      rows: data.turns.map((turn) => ({
        key: `seq-${turn.seq}`,
        label: `#${turn.seq} ${turn.role}${turn.modelKey ? ` · ${turn.modelKey}` : ''}`,
        content: turn.content || '-',
        extra: dateTimeText(turn.createTime),
      })),
    },
    {
      key: 'proposals',
      title: t('pages.ai.agentRun.trailProposals'),
      empty: t('pages.ai.agentRun.trailEmptyProposals'),
      rows: data.proposals.map((proposal) => ({
        key: String(proposal.id),
        label: proposal.toolKey,
        content: proposal.status,
        extra: `${t('pages.ai.agentRun.trailExpireAt')} ${dateTimeText(proposal.expireTime)}`,
      })),
    },
  ];
});
</script>

<template>
  <BasicModal
    :footer="false"
    :fullscreen-button="false"
    :width="760"
    :title="$t('pages.ai.agentRun.detailTitle')"
  >
    <Descriptions
      v-if="detail"
      :column="1"
      :items="items"
      bordered
      size="small"
    />
    <Spin v-if="trailLoading" class="mt-4 w-full" />
    <p v-else-if="trailError" class="text-destructive mt-3 text-xs">
      {{ trailError }}
    </p>
    <template v-else-if="trail">
      <div class="mt-4">
        <p class="text-muted-foreground mb-2 text-sm font-medium">
          {{
            $t('pages.ai.agentRun.trailUsage', {
              agentVersionId: idText(trail.agentVersionId),
              usedTurns: trail.usedTurns,
              maxTurns: trail.maxTurns,
              usedTokens: trail.usedTokens,
              budgetTokens: trail.budgetTokens,
            })
          }}
        </p>
        <Collapse ghost size="small">
          <CollapsePanel
            v-for="section in trailSections"
            :key="section.key"
            :header="section.title"
          >
            <Empty
              v-if="section.rows.length === 0"
              :description="section.empty"
            />
            <div v-else class="flex flex-col gap-2">
              <div
                v-for="row in section.rows"
                :key="row.key"
                class="flex gap-2 text-sm"
              >
                <span class="text-muted-foreground w-32 shrink-0 break-all">
                  {{ row.label }}
                </span>
                <span class="min-w-0 flex-1">
                  <span class="break-all">{{ row.content }}</span>
                  <span
                    v-if="row.extra"
                    class="text-muted-foreground block text-xs"
                  >
                    {{ row.extra }}
                  </span>
                </span>
              </div>
            </div>
          </CollapsePanel>
        </Collapse>
      </div>
    </template>
  </BasicModal>
</template>
