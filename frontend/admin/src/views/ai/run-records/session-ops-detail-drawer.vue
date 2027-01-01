<script setup lang="ts">
import type { AiChatSessionOpsDetail } from '@mud/contracts/ai';
import type { DescriptionsProps } from 'antdv-next';

import { computed, ref } from 'vue';

import { aiChatSessionOpsDetail } from '@/api/ai/agent-run';
import { useVbenDrawer } from '@/components';
import { formatDateTime } from '@mud/foundation';
import { useMudI18n } from '@mud/ui/locales';
import { Descriptions, Empty, Spin, Tag } from 'antdv-next';

interface DrawerData {
  sessionId?: string;
}

const { t } = useMudI18n();
const loading = ref(false);
const detail = ref<AiChatSessionOpsDetail>();

function userLabel(current: {
  userId: number | string;
  userName?: null | string;
  userNickName?: null | string;
}) {
  const label = [current.userNickName, current.userName]
    .filter(Boolean)
    .join(' / ');
  return label || String(current.userId);
}

function agentLabel(current: {
  agentId?: null | number | string;
  agentVersionId?: null | number | string;
}) {
  if (current.agentId == null) {
    return '—';
  }
  return current.agentVersionId == null
    ? String(current.agentId)
    : `${current.agentId} / v${current.agentVersionId}`;
}

const items = computed<DescriptionsProps['items']>(() => {
  const current = detail.value;
  if (!current) {
    return [];
  }
  return [
    {
      label: t('pages.ai.runRecords.session.detailUser'),
      value: userLabel(current),
    },
    {
      label: t('pages.ai.runRecords.session.detailSessionId'),
      value: current.sessionId,
    },
    {
      label: t('pages.ai.runRecords.session.detailModel'),
      value: current.modelKey,
    },
    {
      label: t('pages.ai.runRecords.session.detailAgent'),
      value: agentLabel(current),
    },
    {
      label: t('pages.ai.runRecords.session.detailScope'),
      value: `${current.scopeKind} / ${current.scopeId}`,
    },
    {
      label: t('pages.ai.runRecords.session.detailTurns'),
      value: String(current.turnCount),
    },
    {
      label: t('pages.ai.runRecords.session.detailTokens'),
      value: `${current.inputTokens} / ${current.outputTokens}`,
    },
    {
      label: t('pages.ai.runRecords.session.detailLastMessageAt'),
      value: formatDateTime(current.lastMessageAt),
    },
    {
      label: t('pages.ai.runRecords.session.detailCreateTime'),
      value: formatDateTime(current.createTime ?? undefined),
    },
  ];
});

const [BasicDrawer, drawerApi] = useVbenDrawer({
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = drawerApi.getData() as DrawerData;
    detail.value = undefined;
    if (!data?.sessionId) {
      return null;
    }
    loading.value = true;
    try {
      detail.value = await aiChatSessionOpsDetail(data.sessionId);
    } catch (error) {
      console.error(error);
      detail.value = undefined;
    } finally {
      loading.value = false;
    }
    return null;
  },
});
</script>

<template>
  <BasicDrawer
    :title="$t('pages.ai.runRecords.session.detailTitle')"
    :width="920"
  >
    <Spin :spinning="loading" size="large">
      <Empty
        v-if="!loading && !detail"
        :description="$t('pages.ai.runRecords.session.detailEmpty')"
      />
      <div v-else-if="detail" class="flex flex-col gap-4">
        <Descriptions :column="2" :items="items" bordered size="small" />

        <div>
          <div class="mb-2 text-[15px] font-medium">
            {{ $t('pages.ai.runRecords.session.turnsTitle') }}
          </div>
          <div v-if="detail.hasMore" class="text-muted-foreground mb-2 text-xs">
            {{
              $t('pages.ai.runRecords.session.turnsTruncated', {
                count: detail.turns.length,
              })
            }}
          </div>
          <Empty
            v-if="detail.turns.length === 0"
            :description="$t('pages.ai.runRecords.session.turnsEmpty')"
          />
          <div v-else class="flex flex-col gap-3">
            <div
              v-for="turn in detail.turns"
              :key="turn.seq"
              class="border-border rounded-lg border p-3"
            >
              <div
                class="text-muted-foreground mb-2 flex flex-wrap items-center gap-2 text-xs"
              >
                <Tag :color="turn.role === 'assistant' ? 'blue' : 'default'">
                  {{
                    turn.role === 'assistant'
                      ? $t('pages.ai.runRecords.session.turnAssistant')
                      : $t('pages.ai.runRecords.session.turnUser')
                  }}
                </Tag>
                <span>#{{ turn.seq }}</span>
                <span v-if="turn.modelKey">{{ turn.modelKey }}</span>
                <span v-if="turn.degradedFrom">
                  ← {{ turn.degradedFrom }}
                </span>
                <span>{{ formatDateTime(turn.createTime) }}</span>
                <span
                  v-if="
                    turn.role === 'assistant' &&
                    (turn.inputTokens != null || turn.outputTokens != null)
                  "
                >
                  {{
                    $t('pages.ai.runRecords.session.turnTokens', {
                      input: turn.inputTokens ?? 0,
                      output: turn.outputTokens ?? 0,
                    })
                  }}
                </span>
                <span
                  v-if="turn.role === 'assistant' && (turn.durationMs ?? 0) > 0"
                >
                  {{
                    $t('pages.ai.runRecords.session.turnDuration', {
                      ms: turn.durationMs,
                    })
                  }}
                </span>
              </div>
              <div
                v-if="turn.reasoningContent"
                class="text-muted-foreground bg-muted/40 mb-2 rounded p-2 text-xs whitespace-pre-wrap"
              >
                {{ turn.reasoningContent }}
              </div>
              <div class="text-sm break-words whitespace-pre-wrap">
                {{ turn.content }}
              </div>
            </div>
          </div>
        </div>
      </div>
    </Spin>
  </BasicDrawer>
</template>
