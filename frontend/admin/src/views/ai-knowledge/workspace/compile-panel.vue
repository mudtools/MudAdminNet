<script setup lang="ts">
import type { AiKnowledgeCompileStateVo } from '@/api/ai/knowledge/model';
import type { TableColumnsType } from 'antdv-next';

import { computed, h, nextTick, ref } from 'vue';

import {
  aiKnowledgeRecompile,
  aiKnowledgeRecompileDocument,
} from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { ReloadOutlined, SyncOutlined } from '@antdv-next/icons';
import { DataTable } from '@mud/ui/business/data-table';
import { useMudI18n } from '@mud/ui/locales';
import { Alert, Button, Empty, message, Spin, Tag, Tooltip } from 'antdv-next';

import CompileArtifactsDrawer from './compile-artifacts-drawer.vue';
import CompileGraphPanel from './compile-graph-panel.vue';
import { useCompileHealth } from './composables/use-compile-health';
import {
  buildCompileRowDetails,
  buildCompileSummary,
  compileErrorCodeLabel,
  formatCompileDuration,
  formatCompileStage,
  formatUtcTime,
  hasCompileArtifacts,
  hasPreviousArtifactHint,
  resolveCompileStatusMeta,
  resolveRebuildMessage,
} from './utils/compile-presenters';

defineOptions({ name: 'AiKnowledgeCompilePanel' });

const props = defineProps<{
  knowledgeId: string;
  /** 摘要计数变化时自增，驱动面板跟随轮询刷新 */
  refreshToken: number;
}>();

const emit = defineEmits<{ changed: [] }>();

/** 存在编译中文档时的轮询间隔 */
const POLL_INTERVAL = 5000;

const { t } = useMudI18n();
const { hasAccessByCodes } = useAccess();

const canReprocess = computed(() =>
  hasAccessByCodes(['ai:knowledge:document:reprocess']),
);

const statusFilter = ref('all');
const busyDocumentId = ref<null | number | string>(null);
const busyAll = ref(false);
const settingsAnchor = ref<HTMLElement | null>(null);
const graphPanelRef = ref<InstanceType<typeof CompileGraphPanel>>();

const drawerOpen = ref(false);
const drawerDocumentId = ref('');
const drawerFileName = ref('');

const {
  health,
  loading,
  error,
  activeTaskCount,
  lastRefreshedAt,
  lastRefreshedText,
  load,
} = useCompileHealth(
  () => props.knowledgeId,
  () => props.refreshToken,
  t('pages.ai.knowledge.compileLoadFailed'),
  POLL_INTERVAL,
);

/** 「未开启」的成因：本库显式关闭，或跟随全局默认（全局为关） */
const compileDisabledSource = computed(() => {
  if (!health.value?.compileEnabled && health.value?.compileOverridden) {
    return t('pages.ai.knowledge.compileSourceLibrary');
  }
  return t('pages.ai.knowledge.compileSourceGlobal');
});

/**
 * 「去开启」入口：直接展开设置区并滚过去。
 * 只滚动不够——设置卡可能本就在视口内，无位移时用户会以为按钮没反应。
 */
async function scrollToSettings() {
  const opened = graphPanelRef.value?.openSettings?.() ?? true;
  if (!opened) {
    message.warning(t('pages.ai.knowledge.opsNoPermission'));
  }
  await nextTick();
  settingsAnchor.value?.scrollIntoView({ behavior: 'smooth', block: 'start' });
}

function openArtifacts(row: AiKnowledgeCompileStateVo) {
  drawerDocumentId.value = String(row.documentId);
  drawerFileName.value = row.fileName;
  drawerOpen.value = true;
}

const filteredDetails = computed(() => {
  const details = health.value?.details ?? [];
  if (statusFilter.value === 'all') {
    return details;
  }
  return details.filter((item) => item.status === statusFilter.value);
});

/** 状态统计 chip：就绪/排队/编译中/失败/跳过，点击即筛选 */
const statusStats = computed(() => buildCompileSummary(health.value, t));

function toggleFilter(key: string) {
  statusFilter.value = statusFilter.value === key ? 'all' : key;
}

/** 行内详情展开：只展示排障字段，不挤占主表格列 */
const expandedDocumentId = ref<null | number | string>(null);

function toggleDetail(row: AiKnowledgeCompileStateVo) {
  expandedDocumentId.value =
    expandedDocumentId.value === row.documentId ? null : row.documentId;
}

/** 行级/整库重编共用：结果文案以后端为准，成功后刷新健康并通知上层摘要 */
async function runRecompile(target: 'all' | AiKnowledgeCompileStateVo) {
  if (target === 'all') {
    busyAll.value = true;
  } else {
    busyDocumentId.value = target.documentId;
  }
  try {
    const result =
      target === 'all'
        ? await aiKnowledgeRecompile(props.knowledgeId)
        : await aiKnowledgeRecompileDocument(
            props.knowledgeId,
            target.documentId,
          );
    const accepted = result.status === 'accepted';
    message[accepted ? 'success' : 'warning'](
      resolveRebuildMessage(result, t),
    );
    await load(true);
    emit('changed');
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.compileRebuildFailed'),
    );
  } finally {
    busyDocumentId.value = null;
    busyAll.value = false;
  }
}

/** 图谱/本体开关保存后整库重编已入队：同步刷新编译健康并通知上层摘要 */
function handleGraphChanged() {
  void load(true);
  emit('changed');
}

/** 行级重编：编译中不再重复入队；总开关关闭时不展示入口，避免点了才被后端拒绝 */
function canRecompileRow(row: AiKnowledgeCompileStateVo) {
  return (
    canReprocess.value &&
    !!health.value?.compileEnabled &&
    row.status !== 'compiling'
  );
}

const columns = computed<TableColumnsType<AiKnowledgeCompileStateVo>>(() => [
  {
    dataIndex: 'fileName',
    key: 'document',
    ellipsis: true,
    title: t('pages.ai.knowledge.compileColumnDocument'),
    width: 220,
  },
  {
    dataIndex: 'status',
    key: 'status',
    title: t('pages.ai.knowledge.compileColumnStatus'),
    width: 140,
  },
  {
    key: 'counts',
    title: t('pages.ai.knowledge.compileColumnArtifacts'),
    width: 200,
  },
  {
    key: 'stage',
    title: t('pages.ai.knowledge.compileColumnStage'),
    width: 210,
  },
  {
    ellipsis: true,
    key: 'error',
    title: t('pages.ai.knowledge.compileColumnError'),
    width: 140,
  },
  {
    fixed: 'right',
    key: 'action',
    title: t('pages.ai.knowledge.compileColumnAction'),
    width: 230,
  },
]);
</script>

<template>
  <div class="h-full min-h-0">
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
            <!--
            未开启时把状态做成可行动入口：说明成因并跳转到设置卡，
            替代原来与开关各说一遍的静态 Tag。
          -->
            <button
              v-if="health && !health.compileEnabled"
              type="button"
              class="flex items-center gap-1.5 rounded border border-amber-300 bg-amber-50 px-2 py-0.5 text-xs text-amber-700 hover:bg-amber-100"
              @click="scrollToSettings"
            >
              <span class="h-1.5 w-1.5 rounded-full bg-amber-500" />
              {{ $t('pages.ai.knowledge.compileDisabled') }} ·
              {{ compileDisabledSource }}
              <span class="text-primary font-medium">
                {{ $t('pages.ai.knowledge.compileGoEnable') }}
              </span>
            </button>
            <Tag v-else-if="health" color="success">
              {{ $t('pages.ai.knowledge.compileEnabled') }}
            </Tag>
            <Button
              :icon="h(ReloadOutlined)"
              size="small"
              @click="() => void load()"
            >
              {{ $t('pages.ai.knowledge.compileRefresh') }}
            </Button>
            <Tooltip
              :title="
                health && !health.compileEnabled
                  ? $t('pages.ai.knowledge.compileRebuildDisabledHint')
                  : ''
              "
            >
              <span>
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
                  @click="() => void runRecompile('all')"
                >
                  {{ $t('pages.ai.knowledge.compileRebuildAll') }}
                </Button>
              </span>
            </Tooltip>
          </div>
        </div>

        <div ref="settingsAnchor" class="scroll-mt-3">
          <!-- 图谱/本体/Claim 开关与摘要：编译阶段抽取，开关变化触发整库重编 -->
          <CompileGraphPanel
            ref="graphPanelRef"
            :knowledge-id="knowledgeId"
            :refresh-token="refreshToken"
            @changed="handleGraphChanged"
          />
        </div>

        <!--
        未开启的成因与行动已由页头状态条承载，这里不再重复挂一条横幅挤占表格高度。
      -->
        <Alert v-if="error" :message="error" show-icon type="error" />

        <div
          v-if="health"
          class="text-muted-foreground flex flex-wrap items-center gap-x-2 gap-y-1 text-xs"
        >
          <button
            type="button"
            class="hover:bg-muted rounded px-1.5 py-0.5"
            :class="{ 'bg-muted': statusFilter === 'all' }"
            @click="statusFilter = 'all'"
          >
            {{
              $t('pages.ai.knowledge.compileSummaryDocuments', {
                count: health.documentCount,
              })
            }}
          </button>
          <button
            v-for="item in statusStats"
            :key="item.key"
            type="button"
            class="hover:bg-muted rounded px-1.5 py-0.5"
            :class="[item.className, { 'bg-muted': statusFilter === item.key }]"
            @click="toggleFilter(item.key)"
          >
            {{ item.label }}
          </button>
          <span class="ml-auto">
            <span v-if="activeTaskCount > 0" class="text-blue-600">
              {{
                $t('pages.ai.knowledge.compileAutoRefreshingActive', {
                  seconds: POLL_INTERVAL / 1000,
                })
              }}
              ·
            </span>
            {{
              $t('pages.ai.knowledge.compileLastRefreshed', {
                time: lastRefreshedText,
              })
            }}
          </span>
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
          :scroll="{ x: 1250 }"
          size="small"
        >
          <template #bodyCell="{ column, record, text }">
            <template v-if="column.key === 'document'">
              <div class="min-w-0">
                <div class="truncate">{{ record.fileName }}</div>
                <div
                  v-if="expandedDocumentId === record.documentId"
                  class="text-muted-foreground mt-1 space-y-0.5 text-xs"
                >
                  <div
                    v-for="item in buildCompileRowDetails(record, t)"
                    :key="item.label"
                  >
                    {{ item.label }} {{ item.value }}
                  </div>
                </div>
              </div>
            </template>
            <template v-else-if="column.key === 'status'">
              <Tag
                :color="
                  record.targetReady
                    ? 'success'
                    : resolveCompileStatusMeta(record.status).color
                "
              >
                {{
                  record.targetReady
                    ? $t('pages.ai.knowledge.compileStatusTargetReady')
                    : t(resolveCompileStatusMeta(record.status).label)
                }}
              </Tag>
              <div
                v-if="hasPreviousArtifactHint(record)"
                class="text-muted-foreground mt-1 text-xs"
              >
                {{ $t('pages.ai.knowledge.compilePreviousArtifactAvailable') }}
              </div>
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
              <div>
                {{ formatCompileStage(record.stage, t) || '-' }}
                <span
                  v-if="formatCompileDuration(record, lastRefreshedAt)"
                  class="text-muted-foreground"
                >
                  ·
                  {{
                    $t('pages.ai.knowledge.compileDuration', {
                      value: formatCompileDuration(record, lastRefreshedAt),
                    })
                  }}
                </span>
              </div>
            </template>
            <template v-else-if="column.key === 'error'">
              <div v-if="record.errorCode" class="space-y-0.5">
                <Tooltip
                  :title="
                    record.errorMessage ||
                    compileErrorCodeLabel(record.errorCode, t)
                  "
                >
                  <span class="text-red-500">{{
                    compileErrorCodeLabel(record.errorCode, t)
                  }}</span>
                </Tooltip>
                <div
                  v-if="formatUtcTime(record.nextRetryAtUtc)"
                  class="text-muted-foreground text-xs"
                >
                  {{
                    $t('pages.ai.knowledge.compileNextRetryAt', {
                      time: formatUtcTime(record.nextRetryAtUtc),
                    })
                  }}
                </div>
              </div>
              <span v-else>-</span>
            </template>
            <template v-else-if="column.key === 'action'">
              <div class="flex items-center gap-1">
                <Button size="small" @click="() => toggleDetail(record)">
                  {{
                    expandedDocumentId === record.documentId
                      ? $t('pages.ai.knowledge.compileDetailCollapse')
                      : $t('pages.ai.knowledge.compileDetailExpand')
                  }}
                </Button>
                <Button
                  v-if="hasCompileArtifacts(record)"
                  size="small"
                  @click="() => openArtifacts(record)"
                >
                  {{ $t('pages.ai.knowledge.compileViewArtifacts') }}
                </Button>
                <Button
                  v-if="canRecompileRow(record)"
                  :loading="busyDocumentId === record.documentId"
                  size="small"
                  @click="() => void runRecompile(record)"
                >
                  {{ $t('pages.ai.knowledge.compileRebuildRow') }}
                </Button>
              </div>
            </template>
            <template v-else>{{ text }}</template>
          </template>
        </DataTable>
        <div v-else-if="!error" class="flex flex-1 items-center justify-center">
          <Empty :description="$t('pages.ai.knowledge.compileEmpty')" />
        </div>
      </div>
    </Spin>

    <CompileArtifactsDrawer
      v-model:open="drawerOpen"
      :document-id="drawerDocumentId"
      :file-name="drawerFileName"
      :knowledge-id="knowledgeId"
    />
  </div>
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

/* 数据少时表格不塌陷：给自适应表格一个最小高度，视觉上仍保持一张完整的表 */
.compile-spin :deep(.data-table-auto) {
  min-height: 240px;
}
</style>
