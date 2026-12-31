<script setup lang="ts">
import type { AiAutoTask } from '@mud/contracts/ai';
import type { EntityCardTone } from '@mud/ui/business/entity-card';

import { computed } from 'vue';

import { dictLabel, findDictOption, getDictOptions } from '@/utils/dict';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { EntityCard, EntityCardField } from '@mud/ui/business/entity-card';
import { useI18n } from '@mud/ui/locales';
import { Tag } from 'antdv-next';

import {
  autoTaskLastRunExcerpt,
  autoTaskStatusColor,
  autoTaskStatusLabel,
  canTriggerAutoTask,
  deriveAutoTaskStatus,
  formatSchedule,
} from './auto-task';

defineOptions({ name: 'AiAutoTaskCard' });

const props = defineProps<{
  record: AiAutoTask;
}>();

const emit = defineEmits<{
  delete: [record: AiAutoTask];
  edit: [record: AiAutoTask];
  toggle: [record: AiAutoTask];
  trigger: [record: AiAutoTask];
  viewRuns: [record: AiAutoTask];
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

/** 光晕按综合状态着色：启用绿、暂停琥珀、待收敛天蓝、其余中性 */
const tone = computed<EntityCardTone>(() => {
  switch (status.value) {
    case 'enabled': {
      return 'emerald';
    }
    case 'executorMissing': {
      return 'zinc';
    }
    case 'paused': {
      return 'amber';
    }
    case 'pending': {
      return 'sky';
    }
    default: {
      return 'blue';
    }
  }
});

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
const canTrigger = computed(() => canTriggerAutoTask(props.record));
</script>

<template>
  <EntityCard
    :description="record.description ?? ''"
    icon="lucide:clock"
    :subtitle="agentText"
    :title="record.jobName"
    :tone="tone"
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
      <action-button
        v-access:code="['ai:auto-task:manage']"
        @click="emit('edit', record)"
      >
        {{ $t('pages.ai.agentRun.autoTask.actionEdit') }}
      </action-button>
      <action-button
        v-if="record.triggerType !== 'manual'"
        v-access:code="['ai:auto-task:manage']"
        @click="emit('toggle', record)"
      >
        {{
          record.paused
            ? $t('pages.ai.agentRun.autoTask.actionResume')
            : $t('pages.ai.agentRun.autoTask.actionPause')
        }}
      </action-button>
      <action-button
        v-if="canTrigger"
        v-access:code="['ai:auto-task:manage']"
        @click="emit('trigger', record)"
      >
        {{ $t('pages.ai.agentRun.autoTask.actionTrigger') }}
      </action-button>
      <action-button
        v-access:code="['ai:agent-run:list']"
        @click="emit('viewRuns', record)"
      >
        {{ $t('pages.ai.agentRun.autoTask.actionViewRuns') }}
      </action-button>
      <span class="ml-auto shrink-0">
        <action-button
          v-access:code="['ai:auto-task:manage']"
          danger
          @click="emit('delete', record)"
        >
          {{ $t('pages.ai.agentRun.autoTask.actionDelete') }}
        </action-button>
      </span>
    </template>
  </EntityCard>
</template>
