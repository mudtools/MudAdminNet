<script setup lang="ts">
import type {
  AiKnowledgeCompileHealthVo,
  AiKnowledgeCompileStateVo,
} from '@/api/ai/knowledge/model';
import type { TableColumnsType } from 'antdv-next';

import { computed, h, ref, watch } from 'vue';

import {
  aiKnowledgeCompileHealth,
  aiKnowledgeRecompile,
  aiKnowledgeRecompileDocument,
} from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { ReloadOutlined, SyncOutlined } from '@antdv-next/icons';
import { DataTable } from '@mud/ui/business/data-table';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Empty,
  Select,
  Spin,
  Tag,
  Tooltip,
} from 'antdv-next';

import CompileGraphPanel from './compile-graph-panel.vue';

defineOptions({ name: 'AiKnowledgeCompilePanel' });

const props = defineProps<{
  knowledgeId: string;
  /** 摘要计数变化时自增，驱动面板跟随轮询刷新 */
  refreshToken: number;
}>();

const emit = defineEmits<{ changed: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { hasAccessByCodes } = useAccess();

const canReprocess = computed(() =>
  hasAccessByCodes(['ai:knowledge:document:reprocess']),
);

const health = ref<AiKnowledgeCompileHealthVo | null>(null);
const loading = ref(false);
const error = ref('');
const statusFilter = ref('all');
const busyDocumentId = ref<null | number | string>(null);
const busyAll = ref(false);

/** 编译状态 → 标签配色与文案键 */
const STATUS_META: Record<string, { color: string; label: string }> = {
  pending: {
    color: 'default',
    label: 'pages.ai.knowledge.compileStatusPending',
  },
  compiling: {
    color: 'processing',
    label: 'pages.ai.knowledge.compileStatusCompiling',
  },
  ready: { color: 'success', label: 'pages.ai.knowledge.compileStatusReady' },
  failed: { color: 'error', label: 'pages.ai.knowledge.compileStatusFailed' },
  skipped: {
    color: 'warning',
    label: 'pages.ai.knowledge.compileStatusSkipped',
  },
};

function statusMeta(status: string) {
  return (
    STATUS_META[status] ?? {
      color: 'default',
      label: 'pages.ai.knowledge.compileStatusPending',
    }
  );
}

const filteredDetails = computed(() => {
  const details = health.value?.details ?? [];
  if (statusFilter.value === 'all') {
    return details;
  }
  return details.filter((item) => item.status === statusFilter.value);
});

async function load(silent = false) {
  if (!silent) {
    loading.value = true;
  }
  error.value = '';
  try {
    health.value = await aiKnowledgeCompileHealth(props.knowledgeId);
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.compileLoadFailed');
  } finally {
    loading.value = false;
  }
}

watch(
  () => [props.knowledgeId, props.refreshToken],
  () => void load(true),
  { immediate: true },
);

async function runRecompile(row: AiKnowledgeCompileStateVo) {
  busyDocumentId.value = row.documentId;
  try {
    await aiKnowledgeRecompileDocument(props.knowledgeId, row.documentId);
    await load(true);
    emit('changed');
  } finally {
    busyDocumentId.value = null;
  }
}

async function runRecompileAll() {
  busyAll.value = true;
  try {
    await aiKnowledgeRecompile(props.knowledgeId);
    await load(true);
    emit('changed');
  } finally {
    busyAll.value = false;
  }
}

/** 图谱/本体开关保存后整库重编已入队：同步刷新编译健康并通知上层摘要 */
function handleGraphChanged() {
  void load(true);
  emit('changed');
}

/** 行级重编：编译中不再重复入队；无权限时按钮不出现 */
function canRecompileRow(row: AiKnowledgeCompileStateVo) {
  return canReprocess.value && row.status !== 'compiling';
}

const columns = computed<TableColumnsType<AiKnowledgeCompileStateVo>>(() => [
  {
    dataIndex: 'fileName',
    ellipsis: true,
    title: t('pages.ai.knowledge.compileColumnDocument'),
    width: 200,
  },
  {
    dataIndex: 'status',
    key: 'status',
    title: t('pages.ai.knowledge.compileColumnStatus'),
    width: 100,
  },
  {
    key: 'counts',
    title: t('pages.ai.knowledge.compileColumnArtifacts'),
    width: 190,
  },
  {
    dataIndex: 'stage',
    ellipsis: true,
    key: 'stage',
    title: t('pages.ai.knowledge.compileColumnStage'),
    width: 140,
  },
  {
    ellipsis: true,
    key: 'error',
    title: t('pages.ai.knowledge.compileColumnError'),
  },
  {
    key: 'action',
    title: t('pages.ai.knowledge.compileColumnAction'),
    width: 110,
  },
]);
</script>

<template>
  <Spin :spinning="loading" class="compile-spin">
    <div class="flex h-full min-h-0 flex-col gap-3">
      <div class="flex flex-wrap items-start gap-x-4 gap-y-2 border-b pb-3">
        <div class="min-w-0">
          <div class="text-sm font-medium">
            {{ $t('pages.ai.knowledge.compileTitle') }}
          </div>
          <div class="text-muted-foreground mt-0.5 text-xs">
            {{ $t('pages.ai.knowledge.compileHint') }}
          </div>
        </div>
        <div class="ml-auto flex items-center gap-2">
          <Tag
            v-if="health"
            :color="health.compileEnabled ? 'success' : 'default'"
          >
            {{
              health.compileEnabled
                ? $t('pages.ai.knowledge.compileEnabled')
                : $t('pages.ai.knowledge.compileDisabled')
            }}
          </Tag>
          <Button
            :icon="h(ReloadOutlined)"
            size="small"
            @click="() => void load()"
          >
            {{ $t('pages.ai.knowledge.compileRefresh') }}
          </Button>
          <Button
            :disabled="
              !canReprocess ||
              !health?.compileEnabled ||
              !health?.documentCount ||
              busyAll
            "
            :icon="h(SyncOutlined)"
            size="small"
            type="primary"
            @click="() => void runRecompileAll()"
          >
            {{ $t('pages.ai.knowledge.compileRebuildAll') }}
          </Button>
        </div>
      </div>

      <!-- 图谱/本体开关与摘要：编译阶段抽取，开关变化触发整库重编 -->
      <CompileGraphPanel
        :knowledge-id="knowledgeId"
        :refresh-token="refreshToken"
        @changed="handleGraphChanged"
      />

      <Alert
        v-if="health && !health.compileEnabled"
        :message="$t('pages.ai.knowledge.compileDisabledAlert')"
        show-icon
        type="warning"
      />
      <Alert v-if="error" :message="error" show-icon type="error" />

      <div
        v-if="health"
        class="text-muted-foreground flex flex-wrap items-center gap-x-4 gap-y-1 text-xs"
      >
        <span>
          {{
            $t('pages.ai.knowledge.compileSummaryDocuments', {
              count: health.documentCount,
            })
          }}
        </span>
        <span class="text-emerald-600">
          {{
            $t('pages.ai.knowledge.compileSummaryReady', {
              count: health.readyCount,
            })
          }}
        </span>
        <span v-if="health.failedCount > 0" class="text-red-500">
          {{
            $t('pages.ai.knowledge.compileSummaryFailed', {
              count: health.failedCount,
            })
          }}
        </span>
        <span v-if="health.pendingCount > 0">
          {{
            $t('pages.ai.knowledge.compileSummaryPending', {
              count: health.pendingCount,
            })
          }}
        </span>
        <span v-if="health.skippedCount > 0" class="text-amber-600">
          {{
            $t('pages.ai.knowledge.compileSummarySkipped', {
              count: health.skippedCount,
            })
          }}
        </span>
        <Select v-model:value="statusFilter" class="ml-auto w-32" size="small">
          <a-select-option value="all">
            {{ $t('pages.ai.knowledge.compileFilterAll') }}
          </a-select-option>
          <a-select-option value="pending">
            {{ $t('pages.ai.knowledge.compileStatusPending') }}
          </a-select-option>
          <a-select-option value="compiling">
            {{ $t('pages.ai.knowledge.compileStatusCompiling') }}
          </a-select-option>
          <a-select-option value="ready">
            {{ $t('pages.ai.knowledge.compileStatusReady') }}
          </a-select-option>
          <a-select-option value="failed">
            {{ $t('pages.ai.knowledge.compileStatusFailed') }}
          </a-select-option>
          <a-select-option value="skipped">
            {{ $t('pages.ai.knowledge.compileStatusSkipped') }}
          </a-select-option>
        </Select>
      </div>

      <div
        v-if="health && filteredDetails.length === 0"
        class="flex flex-1 items-center justify-center"
      >
        <Empty :description="$t('pages.ai.knowledge.compileEmpty')" />
      </div>
      <DataTable
        v-else-if="health"
        :columns="columns"
        :data-source="filteredDetails"
        :pagination="false"
        :row-key="(row: AiKnowledgeCompileStateVo) => row.documentId"
        size="small"
      >
        <template #bodyCell="{ column, record, text }">
          <template v-if="column.key === 'status'">
            <Tag :color="statusMeta(record.status).color">
              {{ t(statusMeta(record.status).label) }}
            </Tag>
          </template>
          <template v-else-if="column.key === 'counts'">
            {{
              t('pages.ai.knowledge.compileArtifacts', {
                nodes: record.counts.structureNodes,
                pages: record.counts.pageIndexRows,
                wiki: record.counts.wikiEntries,
              })
            }}
          </template>
          <template v-else-if="column.key === 'stage'">
            {{ record.stage ?? '-' }}
          </template>
          <template v-else-if="column.key === 'error'">
            <Tooltip
              v-if="record.errorCode"
              :title="record.errorMessage || record.errorCode"
            >
              {{ record.errorCode }}
            </Tooltip>
            <span v-else>-</span>
          </template>
          <template v-else-if="column.key === 'action'">
            <Button
              v-if="canRecompileRow(record)"
              :loading="busyDocumentId === record.documentId"
              size="small"
              @click="() => void runRecompile(record)"
            >
              {{ $t('pages.ai.knowledge.compileRebuildRow') }}
            </Button>
          </template>
          <template v-else>{{ text }}</template>
        </template>
      </DataTable>
      <div v-else-if="!error" class="flex flex-1 items-center justify-center">
        <Empty :description="$t('pages.ai.knowledge.compileEmpty')" />
      </div>
    </div>
  </Spin>
</template>

<style scoped>
/*
 * 外层 Spin 的 nested-loading 包装默认不承载高度，会截断 Tabs→面板的高度链，
 * 导致面板与表格缩到内容高度；补齐两层让面板吃满页签内容区，
 * DataTable(autoHeight) 的表体才能按剩余高度自适应。
 */
.compile-spin {
  height: 100%;
}

.compile-spin :deep(.ant-spin-container) {
  height: 100%;
}
</style>
