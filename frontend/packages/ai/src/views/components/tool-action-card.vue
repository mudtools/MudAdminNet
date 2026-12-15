<script setup lang="ts">
import type {
  AiPendingAction,
  AiPendingActionKind,
  AiSchedulingActionDetails,
  AiWorkflowCompleteDetails,
  AiWorkflowStartDetails,
} from '@mud/contracts/ai';

import { computed } from 'vue';

import {
  CheckCircleOutlined,
  ClockCircleOutlined,
  FileTextOutlined,
  SendOutlined,
} from '@antdv-next/icons';
import { Button, Tag } from 'antdv-next';

/**
 * AI 提案确认卡片（提议 + 确认）：模型只能提议，写入必须由用户在此显式确认。
 * document → 文档生成卡片；workflow_start → 发起流程卡片（原话与提取值同屏对照）；
 * workflow_complete → 待办审批卡片（动作、意见、目标节点逐项核对）；
 * scheduling_* → 调度提案卡片（触发/暂停/恢复/新建/修改，逐项核对目标与载荷）。
 */
const props = defineProps<{
  action: AiPendingAction;
  loading?: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [];
}>();

const kind = computed<AiPendingActionKind>(
  () => props.action.actionKind ?? 'document',
);

const formatLabel = computed(() =>
  props.action.format === 'xlsx' ? 'Excel' : 'Word',
);

const startDetails = computed<AiWorkflowStartDetails | null>(() => {
  if (!props.action.detailsJson) {
    return null;
  }
  try {
    return JSON.parse(props.action.detailsJson) as AiWorkflowStartDetails;
  } catch {
    return null;
  }
});

/** 原话 → 提取值对照：先按出处引用排列，再补未声明出处的变量。 */
const startRows = computed(() => {
  const details = startDetails.value;
  if (!details) {
    return [];
  }
  const rows: { field: string; quote: string; value: string }[] = [];
  const seen = new Set<string>();
  for (const source of details.variableSources ?? []) {
    seen.add(source.field);
    rows.push({
      field: source.field,
      quote: source.quote,
      value: formatValue(details.variables?.[source.field]),
    });
  }
  for (const [field, value] of Object.entries(details.variables ?? {})) {
    if (!seen.has(field)) {
      rows.push({ field, quote: '', value: formatValue(value) });
    }
  }
  return rows;
});

const completeDetails = computed<AiWorkflowCompleteDetails | null>(() => {
  if (!props.action.detailsJson) {
    return null;
  }
  try {
    return JSON.parse(props.action.detailsJson) as AiWorkflowCompleteDetails;
  } catch {
    return null;
  }
});

/** 审批要素：动作固定首行，其次意见与目标节点（无值不占位）。 */
const completeRows = computed(() => {
  const details = completeDetails.value;
  if (!details) {
    return [];
  }
  const rows = [
    { field: '动作', value: details.actionLabel || details.action },
  ];
  if (details.comment) {
    rows.push({ field: '意见', value: details.comment });
  }
  if (details.targetNode) {
    rows.push({ field: '下一节点', value: details.targetNode });
  }
  return rows;
});

const completeTagColor = computed(() =>
  completeDetails.value?.action === 'REJECT' ? 'error' : 'success',
);

/**
 * 调度卡片类型标签：以提案种类为准（detailsJson 损坏也能保持语义），
 * 避免五种都写成「调度任务」。
 */
const schedulingTagLabel = computed(() => {
  switch (kind.value) {
    case 'scheduling_add_job':
      return '新建任务';
    case 'scheduling_pause':
      return '暂停任务';
    case 'scheduling_resume':
      return '恢复任务';
    case 'scheduling_trigger':
      return '手动触发';
    case 'scheduling_update_job':
      return '修改任务';
    default:
      return '调度任务';
  }
});

const schedulingTagColor = computed(() => {
  switch (kind.value) {
    case 'scheduling_add_job':
      return 'purple';
    case 'scheduling_pause':
      return 'warning';
    case 'scheduling_resume':
      return 'success';
    case 'scheduling_update_job':
      return 'cyan';
    default:
      return 'processing';
  }
});

const schedulingDetails = computed<AiSchedulingActionDetails | null>(() => {
  if (!props.action.detailsJson) {
    return null;
  }
  try {
    return JSON.parse(props.action.detailsJson) as AiSchedulingActionDetails;
  } catch {
    return null;
  }
});

/** 调度提案要素行：目标寻址 + 关键载荷（无值不占位）。 */
const schedulingRows = computed<{ field: string; value: string }[]>(() => {
  const details = schedulingDetails.value;
  if (!details) {
    return [];
  }
  const rows: { field: string; value: string }[] = [];
  const push = (field: string, value: unknown) => {
    if (value === null || value === undefined || value === '') {
      return;
    }
    rows.push({ field, value: formatValue(value) });
  };
  if (details.action === 'trigger') {
    push('任务', details.taskDisplayName ?? details.jobKey);
    push('执行器', details.executorName);
    push('分组', details.group);
    push('参数', details.jobParams);
    push('工作流上下文', details.wfContext);
    push('下一次计划触发', details.preview?.nextFireTime);
    return rows;
  }
  if (details.action === 'pause' || details.action === 'resume') {
    push('任务', details.taskDisplayName ?? details.jobKey);
    push('执行器', details.executorName);
    push('分组', details.group);
    push('当前状态', details.preview?.triggerState);
    const scheduled = details.preview?.scheduled;
    push(
      '已排入计划',
      scheduled === undefined ? null : scheduled ? '是' : '否',
    );
    return rows;
  }
  const body = details.body;
  if (!body) {
    return rows;
  }
  push('任务名', body.jobName);
  push('执行器', body.executorName);
  const triggerType = (body.triggerType ?? '').trim().toLowerCase();
  push('触发方式', body.triggerType);
  push(
    triggerType === 'cron' ? 'Cron 表达式' : '间隔（秒）',
    body.cronExpression ?? body.intervalSeconds,
  );
  push('任务参数', body.jobParams);
  push('失败重试次数', body.maxRetryTimes);
  push('重试间隔（秒）', body.retryInterval);
  push('说明', body.description);
  push('运行状态', body.paused ? '暂停中' : '运行中');
  const preview = details.preview;
  if (preview?.changedFields?.length) {
    rows.push({ field: '变更字段', value: preview.changedFields.join('、') });
  }
  push('后续触发时刻', preview?.nextFireTimes?.join('、'));
  return rows;
});

const isScheduling = computed(() => kind.value.startsWith('scheduling_'));

const confirmLabel = computed(() => {
  switch (kind.value) {
    case 'scheduling_add_job':
      return '确认新建';
    case 'scheduling_pause':
      return '确认暂停';
    case 'scheduling_resume':
      return '确认恢复';
    case 'scheduling_trigger':
      return '确认触发';
    case 'scheduling_update_job':
      return '确认修改';
    case 'workflow_complete':
      return '确认办理';
    case 'workflow_start':
      return '确认发起';
    default:
      return `确认生成${formatLabel.value}`;
  }
});

function formatValue(value: unknown): string {
  if (value === null || value === undefined) {
    return '—';
  }
  if (typeof value === 'string') {
    return value;
  }
  if (typeof value === 'number' || typeof value === 'boolean') {
    return String(value);
  }
  try {
    return JSON.stringify(value);
  } catch {
    return String(value);
  }
}
</script>

<template>
  <div
    v-if="kind === 'workflow_start'"
    class="bg-card flex flex-col gap-2 rounded-lg border border-dashed px-3 py-2"
  >
    <div class="flex items-center gap-2 text-sm font-medium">
      <SendOutlined />
      <span class="truncate">{{ action.title }}</span>
      <Tag class="ml-auto">发起流程</Tag>
    </div>
    <div class="text-muted-foreground text-xs leading-5">
      {{ action.summary }}
    </div>
    <ul
      v-if="startRows.length"
      class="bg-muted/40 text-muted-foreground flex flex-col gap-1 rounded-md px-2 py-1.5 text-xs"
    >
      <li
        v-for="row in startRows"
        :key="row.field"
        class="grid grid-cols-[minmax(0,7rem)_1fr] gap-2"
      >
        <span class="truncate opacity-80" :title="row.field">{{
          row.field
        }}</span>
        <span class="truncate">
          <span v-if="row.quote" class="mr-1 opacity-70"
            >“{{ row.quote }}”→</span
          >
          {{ row.value }}
        </span>
      </li>
    </ul>
    <div class="flex items-center justify-end gap-2">
      <Button :disabled="loading" size="small" @click="emit('cancel')">
        取消
      </Button>
      <Button
        :loading="loading"
        size="small"
        type="primary"
        @click="emit('confirm')"
      >
        {{ confirmLabel }}
      </Button>
    </div>
  </div>

  <div
    v-else-if="kind === 'workflow_complete'"
    class="bg-card flex flex-col gap-2 rounded-lg border border-dashed px-3 py-2"
  >
    <div class="flex items-center gap-2 text-sm font-medium">
      <CheckCircleOutlined />
      <span class="truncate">{{ action.title }}</span>
      <Tag class="ml-auto" :color="completeTagColor">
        {{ completeDetails?.actionLabel ?? '办理' }}
      </Tag>
    </div>
    <div class="text-muted-foreground text-xs leading-5">
      {{ action.summary }}
    </div>
    <ul
      v-if="completeRows.length"
      class="bg-muted/40 text-muted-foreground flex flex-col gap-1 rounded-md px-2 py-1.5 text-xs"
    >
      <li
        v-for="row in completeRows"
        :key="row.field"
        class="grid grid-cols-[minmax(0,7rem)_1fr] gap-2"
      >
        <span class="truncate opacity-80">{{ row.field }}</span>
        <span class="truncate">{{ row.value }}</span>
      </li>
    </ul>
    <div class="flex items-center justify-end gap-2">
      <Button :disabled="loading" size="small" @click="emit('cancel')">
        取消
      </Button>
      <Button
        :loading="loading"
        size="small"
        type="primary"
        @click="emit('confirm')"
      >
        {{ confirmLabel }}
      </Button>
    </div>
  </div>

  <div
    v-else-if="isScheduling"
    class="bg-card flex flex-col gap-2 rounded-lg border border-dashed px-3 py-2"
  >
    <div class="flex items-center gap-2 text-sm font-medium">
      <ClockCircleOutlined />
      <span class="truncate">{{ action.title }}</span>
      <Tag class="ml-auto" :color="schedulingTagColor">{{
        schedulingTagLabel
      }}</Tag>
    </div>
    <div class="text-muted-foreground text-xs leading-5">
      {{ action.summary }}
    </div>
    <ul
      v-if="schedulingRows.length"
      class="bg-muted/40 text-muted-foreground flex flex-col gap-1 rounded-md px-2 py-1.5 text-xs"
    >
      <li
        v-for="row in schedulingRows"
        :key="row.field"
        class="grid grid-cols-[minmax(0,7rem)_1fr] gap-2"
      >
        <span class="truncate opacity-80" :title="row.field">{{
          row.field
        }}</span>
        <span class="truncate">{{ row.value }}</span>
      </li>
    </ul>
    <div class="flex items-center justify-end gap-2">
      <Button :disabled="loading" size="small" @click="emit('cancel')">
        取消
      </Button>
      <Button
        :loading="loading"
        size="small"
        type="primary"
        @click="emit('confirm')"
      >
        {{ confirmLabel }}
      </Button>
    </div>
  </div>

  <div
    v-else
    class="bg-card flex flex-col gap-2 rounded-lg border border-dashed px-3 py-2"
  >
    <div class="flex items-center gap-2 text-sm font-medium">
      <FileTextOutlined />
      <span class="truncate">{{ action.title }}</span>
      <Tag class="ml-auto">{{ formatLabel }}</Tag>
    </div>
    <div class="text-muted-foreground text-xs leading-5">
      {{ action.summary }}
    </div>
    <div class="flex items-center justify-end gap-2">
      <Button :disabled="loading" size="small" @click="emit('cancel')">
        取消
      </Button>
      <Button
        :loading="loading"
        size="small"
        type="primary"
        @click="emit('confirm')"
      >
        {{ confirmLabel }}
      </Button>
    </div>
  </div>
</template>
