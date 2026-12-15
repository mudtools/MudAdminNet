<script setup lang="ts">
import type { AiUsageItem, AiUsageRecord } from "@/api/ai/usage/model"

import { computed, ref, watch } from "vue"

import { aiUsageRecords } from "@/api/ai/usage"
import { formatDateTime } from "@mud/foundation"
import { useI18n } from "@mud/ui/locales"
import { useVbenModal } from "@mud/ui/popup"
import { Alert, Empty, Table, Tag } from "antdv-next"

import {
  formatCompactNumber,
  formatDurationMs,
  formatExactNumber,
} from "../format"

defineOptions({ name: "AiUsageDetailModal" })

const props = defineProps<{
  days: number
  modelKey: string
  modelName?: null | string
  open: boolean
  scene: string
  summary?: AiUsageItem | null
}>()
const emit = defineEmits<{ "update:open": [value: boolean] }>()

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string
}

const PAGE_SIZE = 20
const loading = ref(false)
const error = ref("")
const rows = ref<AiUsageRecord[]>([])
const total = ref(0)
const pageNum = ref(1)
const pageSize = ref(PAGE_SIZE)
let loadRequestSeq = 0

const [BasicModal, modalApi] = useVbenModal({
  contentClass: "usage-detail-content",
  footer: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      emit("update:open", false)
    }
  },
  width: 1180,
})

watch(
  () => props.open,
  (open) => {
    if (open) {
      modalApi.open()
    } else {
      void modalApi.close()
    }
  },
  { immediate: true }
)

const SCENE_COLORS = {
  chat: "blue",
  index: "orange",
  retrieval: "cyan",
  memory: "purple",
} as const

const SCENE_LABELS = {
  chat: () => t("pages.ai.usage.scenes.chat"),
  index: () => t("pages.ai.usage.scenes.index"),
  retrieval: () => t("pages.ai.usage.scenes.retrieval"),
  memory: () => t("pages.ai.usage.scenes.memory"),
} as const

const sceneLabel = computed(
  () =>
    SCENE_LABELS[props.scene as keyof typeof SCENE_LABELS]?.() ?? props.scene
)

const sceneColor = computed(
  () => SCENE_COLORS[props.scene as keyof typeof SCENE_COLORS] ?? "default"
)

const title = computed(() =>
  t("pages.ai.usage.detailTitle", {
    model: props.modelName || props.modelKey || "-",
  })
)

const WINDOW_KEYS: Record<number, string> = {
  7: "pages.ai.usage.last7Days",
  30: "pages.ai.usage.last30Days",
  90: "pages.ai.usage.last90Days",
}

const windowLabel = computed(() => {
  const key = WINDOW_KEYS[props.days]
  return key ? t(key) : t("pages.ai.usage.windowDays", { days: props.days })
})

function percent(value: number) {
  return `${(value * 100).toFixed(1)}%`
}

/** 汇总条：紧凑口径给屏幕看，精确口径放悬浮提示里对账 */
function summaryLine(summary: AiUsageItem, compact: boolean) {
  const rate =
    summary.calls === 0 ? 0 : (summary.calls - summary.failures) / summary.calls
  return t("pages.ai.usage.detailSummary", {
    calls: summary.calls,
    duration: compact
      ? formatDurationMs(summary.avgDurationMs)
      : `${formatExactNumber(summary.avgDurationMs)} ms`,
    failures: summary.failures,
    input: compact
      ? formatCompactNumber(summary.inputTokens)
      : formatExactNumber(summary.inputTokens),
    output: compact
      ? formatCompactNumber(summary.outputTokens)
      : formatExactNumber(summary.outputTokens),
    rate: percent(rate),
  })
}

const summaryText = computed(() =>
  props.summary ? summaryLine(props.summary, true) : ""
)
const summaryExact = computed(() =>
  props.summary ? summaryLine(props.summary, false) : ""
)

const columns = computed(() => [
  {
    title: t("pages.ai.usage.detailTime"),
    dataIndex: "createTime",
    key: "createTime",
    width: 170,
  },
  {
    title: t("pages.ai.usage.detailUser"),
    dataIndex: "userName",
    key: "userName",
    width: 130,
    ellipsis: true,
  },
  { title: t("pages.ai.usage.detailStatus"), key: "status", width: 90 },
  { title: t("pages.ai.usage.detailType"), key: "type", width: 160 },
  {
    title: t("pages.ai.usage.detailDegradedFrom"),
    dataIndex: "degradedFrom",
    key: "degradedFrom",
    width: 150,
    ellipsis: true,
  },
  { title: t("pages.ai.usage.tokens"), key: "tokens", width: 180 },
  {
    title: t("pages.ai.usage.detailDuration"),
    dataIndex: "durationMs",
    key: "duration",
    width: 110,
  },
])

const pagination = computed(() => ({
  current: pageNum.value,
  pageSize: pageSize.value,
  showQuickJumper: true,
  showSizeChanger: true,
  showTotal: (value: number) =>
    t("pages.ai.usage.detailTotal", { total: value }),
  total: total.value,
}))

async function load() {
  const current = ++loadRequestSeq
  const modelKey = props.modelKey
  if (!modelKey) {
    rows.value = []
    total.value = 0
    loading.value = false
    return
  }
  loading.value = true
  try {
    const result = await aiUsageRecords({
      days: props.days,
      modelKey,
      pageNum: pageNum.value,
      pageSize: pageSize.value,
      scene: props.scene,
    })
    if (current === loadRequestSeq) {
      rows.value = result.rows ?? []
      total.value = result.total ?? 0
      error.value = ""
    }
  } catch (caught) {
    if (current === loadRequestSeq) {
      error.value =
        caught instanceof Error
          ? caught.message
          : t("pages.ai.usage.detailLoadFailed")
      rows.value = []
      total.value = 0
    }
  } finally {
    if (current === loadRequestSeq) {
      loading.value = false
    }
  }
}

function handleTableChange(page: { current?: number; pageSize?: number }) {
  pageNum.value = page.current ?? 1
  pageSize.value = page.pageSize ?? PAGE_SIZE
  void load()
}

watch(
  () => [props.open, props.modelKey, props.scene, props.days],
  ([open]) => {
    if (!open) {
      ++loadRequestSeq
      rows.value = []
      total.value = 0
      error.value = ""
      loading.value = false
      pageNum.value = 1
      pageSize.value = PAGE_SIZE
      return
    }
    pageNum.value = 1
    void load()
  },
  { immediate: true }
)
</script>

<template>
  <BasicModal :title="title">
    <div class="flex h-full min-h-0 flex-col gap-3">
      <div class="flex shrink-0 flex-wrap items-center gap-2">
        <Tag :color="sceneColor">{{ sceneLabel }}</Tag>
        <span class="text-muted-foreground text-xs">{{ windowLabel }}</span>
        <span v-if="summary" class="text-xs" :title="summaryExact">
          {{ summaryText }}
        </span>
      </div>
      <Alert class="shrink-0" :message="$t('pages.ai.usage.detailScopeHint')" show-icon type="info" />
      <Alert v-if="error" class="shrink-0" :message="error" show-icon type="error" />
      <div class="usage-detail-table min-h-0 flex-1">
        <Table :columns="columns" :data-source="rows" :loading="loading" :pagination="pagination" :scroll="{ x: 'max-content', y: '100%' }" row-key="id" size="small" @change="handleTableChange">
          <template #bodyCell="{ column, record }">
            <template v-if="column.key === 'createTime'">
              <span class="text-xs whitespace-nowrap">
                {{
                  record.createTime ? formatDateTime(record.createTime) : '-'
                }}
              </span>
            </template>
            <template v-else-if="column.key === 'userName'">
              <span class="text-xs">
                {{ record.userName || record.userId || '-' }}
              </span>
            </template>
            <template v-else-if="column.key === 'status'">
              <Tag :color="record.success ? 'green' : 'red'">
                {{
                  record.success
                    ? $t('pages.ai.usage.detailSuccess')
                    : $t('pages.ai.usage.detailFailure')
                }}
              </Tag>
            </template>
            <template v-else-if="column.key === 'type'">
              <div class="flex flex-wrap items-center gap-1">
                <Tag v-if="record.isSubCall" color="purple">
                  {{ $t('pages.ai.usage.detailSubCall') }}
                </Tag>
                <Tag :color="record.stream ? 'blue' : 'default'">
                  {{
                    record.stream
                      ? $t('pages.ai.usage.detailStream')
                      : $t('pages.ai.usage.detailNonStream')
                  }}
                </Tag>
              </div>
            </template>
            <template v-else-if="column.key === 'degradedFrom'">
              <span class="text-xs">{{ record.degradedFrom || '-' }}</span>
            </template>
            <template v-else-if="column.key === 'tokens'">
              <span class="text-success tabular-nums" :title="formatExactNumber(record.inputTokens)">
                {{ formatCompactNumber(record.inputTokens) }}
              </span>
              <span class="text-muted-foreground mx-1">/</span>
              <span class="text-warning tabular-nums" :title="formatExactNumber(record.outputTokens)">
                {{ formatCompactNumber(record.outputTokens) }}
              </span>
            </template>
            <template v-else-if="column.key === 'duration'">
              <span class="tabular-nums" :title="`${formatExactNumber(record.durationMs)} ms`">
                {{ formatDurationMs(record.durationMs) }}
              </span>
            </template>
          </template>
          <template #emptyText>
            <div class="flex items-center justify-center py-8">
              <Empty :description="$t('pages.ai.usage.detailEmpty')" :image-size="60" />
            </div>
          </template>
        </Table>
      </div>
    </div>
  </BasicModal>
</template>

<style>
/*
 * 明细弹窗内容区随视口收敛：普通态按视口高度占满并裁掉外层滚动，
 * 只让表体滚动、分页贴底；全屏时由弹窗本体分配高度。
 */
.vben-modal .usage-detail-content {
  height: 80vh;
  max-height: calc(100vh - 180px);
  overflow: hidden;
}

.vben-modal .usage-detail-content > .vben-modal-content {
  height: 100%;
  min-height: 0;
}

.vben-modal.vben-modal-fullscreen .usage-detail-content {
  height: 100%;
  max-height: none;
}
</style>

<style scoped>
/*
 * 表格自适应高度：antd 的 scroll.y 只是表体 max-height，行数少时表格会缩到内容高度，
 * 分页无法贴底。这里把 wrapper/spin/table 改为纵向 flex，由表体吃掉剩余空间，
 * 实现「表头固定 + 表体滚动 + 分页贴底」，空数据时占位区撑满表体并垂直居中。
 */
.usage-detail-table :deep(.ant-table-wrapper) {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.usage-detail-table :deep(.ant-spin),
.usage-detail-table :deep(.ant-spin-nested-loading),
.usage-detail-table :deep(.ant-spin-container),
.usage-detail-table :deep(.ant-table),
.usage-detail-table :deep(.ant-table-container) {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
}

.usage-detail-table :deep(.ant-table-header),
.usage-detail-table :deep(.ant-table-pagination) {
  flex: none;
}

.usage-detail-table :deep(.ant-table-body) {
  flex: 1;
  min-height: 0;
  max-height: none !important;
  overflow-y: auto !important;
}

.usage-detail-table :deep(.ant-table-body > table:has(.ant-table-placeholder)) {
  height: 100%;
}

.usage-detail-table
  :deep(.ant-table-tbody > tr.ant-table-placeholder > .ant-table-cell) {
  vertical-align: middle;
}
</style>
