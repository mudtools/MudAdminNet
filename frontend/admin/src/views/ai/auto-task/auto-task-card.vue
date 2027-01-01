<script setup lang="ts">
import type { AiAutoTask } from '@mud/contracts/ai';
import type { CardActionItem } from '@mud/ui/business/entity-card';

import { computed } from 'vue';

import { dictLabel, findDictOption, getDictOptions } from '@/utils/dict';
import { DictEnum, formatDateTime } from '@mud/foundation';
import {
  CardActions,
  EntityCard,
  EntityCardField,
} from '@mud/ui/business/entity-card';
import { useI18n } from '@mud/ui/locales';
import { Tag } from 'antdv-next';

import {
  autoTaskLastRunExcerpt,
  autoTaskStatusColor,
  autoTaskStatusLabel,
  deriveAutoTaskStatus,
  formatSchedule,
} from './auto-task';

defineOptions({ name: 'AiAutoTaskCard' });

const props = defineProps<{
  actions: CardActionItem[];
  record: AiAutoTask;
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const runStatusOptions = computed(() =>
  getDictOptions(DictEnum.AI_AGENT_RUN_STATUS),
);

const status = computed(() => deriveAutoTaskStatus(props.record));
const statusColor = computed(() => autoTaskStatusColor(status.value));
const statusLabel = computed(() => autoTaskStatusLabel(status.value, t));

const agentText = computed(
  () => props.record.agentName || t('pages.ai.agentRun.autoTask.agentDeleted'),
);
const scheduleText = computed(() => formatSchedule(props.record.schedule, t));
const nextFireText = computed(() => {
  const value = props.record.nextFireTime;
  return value ? formatDateTime(value) || value : '';
});
const lastRunExcerpt = computed(() => autoTaskLastRunExcerpt(props.record));
const lastRunTime = computed(() => {
  const lastRun = props.record.lastRun;
  return lastRun
    ? formatDateTime(lastRun.finishedAt ?? lastRun.createTime) || ''
    : '';
});
const lastRunStatusText = computed(() =>
  props.record.lastRun
    ? dictLabel(runStatusOptions.value, props.record.lastRun.status)
    : '',
);
const lastRunStatusColor = computed(() =>
  props.record.lastRun
    ? (findDictOption(runStatusOptions.value, props.record.lastRun.status)
        ?.listClass ?? 'default')
    : 'default',
);
</script>

<template>
  <EntityCard
    :description="record.description ?? ''"
    icon="lucide:clock"
    :subtitle="agentText"
    :title="record.jobName"
  >
    <template #tags>
      <Tag :color="statusColor">{{ statusLabel }}</Tag>
      <Tag v-if="!record.agentAvailable" color="warning">
        {{ $t('pages.ai.agentRun.autoTask.agentUnavailable') }}
      </Tag>
    </template>

    <template #meta>
      <EntityCardField
        :label="$t('pages.ai.agentRun.autoTask.columnSchedule')"
        :text="scheduleText"
      >
        {{ scheduleText }}
      </EntityCardField>
      <EntityCardField
        :label="$t('pages.ai.agentRun.autoTask.columnNextFireTime')"
        :text="nextFireText"
      >
        <span v-if="nextFireText">{{ nextFireText }}</span>
        <span v-else class="text-muted-foreground">
          {{ $t('pages.ai.agentRun.autoTask.nextFireTimeEmpty') }}
        </span>
      </EntityCardField>
      <EntityCardField
        :label="$t('pages.ai.agentRun.autoTask.columnLastRun')"
        wrap
      >
        <template v-if="record.lastRun">
          <Tag :color="lastRunStatusColor">{{ lastRunStatusText }}</Tag>
          <span class="text-muted-foreground text-xs">{{ lastRunTime }}</span>
          <span
            v-if="lastRunExcerpt"
            class="text-muted-foreground w-full truncate text-xs"
            :title="lastRunExcerpt"
          >
            {{ lastRunExcerpt }}
          </span>
        </template>
        <span v-else class="text-muted-foreground">
          {{ $t('pages.ai.agentRun.autoTask.lastRunEmpty') }}
        </span>
      </EntityCardField>
    </template>

    <template #actions>
      <CardActions :items="actions" />
    </template>
  </EntityCard>
</template>
