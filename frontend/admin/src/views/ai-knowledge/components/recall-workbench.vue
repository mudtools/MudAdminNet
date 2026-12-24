<script setup lang="ts">
import type {
  AiKnowledgePreviewItem,
  AiKnowledgePreviewTrace,
  AiMetadataFilter,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import type {
  MetadataFilterDraft,
  MetadataFilterError,
} from '../utils/metadata-filter';

import { computed, h, onMounted, ref, watch } from 'vue';

import {
  aiKnowledgeLimits,
  aiKnowledgePreview,
  aiKnowledgePreviewExport,
  aiKnowledgePreviewExportMulti,
} from '@/api/ai/knowledge';
import { ModelSelect } from '@/components/model-select';
import { downloadFileFromBlob } from '@/utils/download';
import { SearchOutlined } from '@antdv-next/icons';
import { HighlightedSnippet } from '@mud/ai/views';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Empty,
  Input,
  InputNumber,
  message,
  Segmented,
  Select,
  Switch,
  Tag,
  Tooltip,
} from 'antdv-next';

import {
  buildMetadataFilter,
  createEmptyFilterDraft,
  metadataFilterOperators,
  parseMetadataSchema,
} from '../utils/metadata-filter';
import KnowledgeChunksDrawer from './knowledge-chunks-drawer.vue';

/** 召回目标库：单元素为单库模式（可用元数据过滤/库级重排默认值），多元素为跨库对比模式。 */
export interface RecallTarget {
  id: string;
  name: string;
  readyCount: number;
  /** 停用库禁选；缺省视为启用（工作台摘要路径不带该字段） */
  enabled?: boolean;
  /** 向量模型不可用（如模型被删）：禁选并在提交前拦截；缺省视为可用 */
  embeddingModelUnavailable?: boolean;
  rerankModelKey?: null | string;
  metadataSchemaJson?: null | string;
  /** 库级查询增强开关；开启后召回测试可选启用多查询扩展 */
  queryExpansionEnabled?: boolean;
}

defineOptions({ name: 'AiKnowledgeRecallWorkbench' });

const props = defineProps<{
  /** 分段正文需要 ai:knowledge:read + ReadBit */
  canRead: boolean;
  /** 是否展示导出入口（单库/多库均可用，无结果时按钮随空态隐藏） */
  showExport: boolean;
  targets: RecallTarget[];
}>();

/** 供父级（工作台自验）读取当前结果并复用分段定位，避免第二套结果状态。 */
defineExpose({
  getItems: () => previewItems.value,
  openChunks,
});

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const isSingle = computed(() => props.targets.length === 1);
const knowledgeIds = computed(() => props.targets.map((target) => target.id));
/** 单库专属：元数据 schema 只对唯一选中的库生效 */
const metadataSchemaJson = computed(() =>
  isSingle.value ? (props.targets[0]?.metadataSchemaJson ?? null) : null,
);

const previewQuery = ref('');
const previewLoading = ref(false);
const previewItems = ref<AiKnowledgePreviewItem[]>([]);
const previewElapsed = ref(0);
const previewIncludeTrace = ref(false);
const previewTrace = ref<AiKnowledgePreviewTrace | null>(null);
/** 查询增强：仅在所选库至少一个开启库级开关时展示；默认关闭（开关关闭时零模型调用）。 */
const canExpandQuery = computed(() =>
  props.targets.some((target) => target.queryExpansionEnabled === true),
);
const previewEnableQueryExpansion = ref(false);
/** 结果视图：平铺按分数降序；分组视图组间按组内最高分、组内仍按分数 */
const groupedView = ref(false);
/** Knn 二段融合的词项相似度明细（键为分段 ID），仅轨迹请求时返回。 */
const termSimilarityEntries = computed(() => {
  const source = previewTrace.value?.termSimilarities;
  if (!source) {
    return [] as Array<{ id: string; value: string }>;
  }
  return Object.entries(source)
    .map(([id, value]) => ({
      id,
      value: Number.isFinite(value) ? value.toFixed(3) : String(value),
    }))
    .sort((a, b) => (a.id === b.id ? 0 : a.id < b.id ? -1 : 1));
});
/** 本地兜底默认值：/limits 拉取失败时初始值与输入框 placeholder 共用，消除「显示为空、提交却按默认执行」的口径差。 */
const FallbackTopK = 5;
const FallbackThreshold = 0.2;
const previewTopK = ref(FallbackTopK);
const previewThreshold = ref(FallbackThreshold);

// —— 元数据过滤条件构造器（仅单库模式）：字段来自库级 schema，提交前本地校验 ——
const OPERATOR_LABEL_KEYS: Record<string, string> = {
  '=': 'metadataOpEquals',
  '<': 'metadataOpLessThan',
  '>': 'metadataOpGreaterThan',
  '≠': 'metadataOpNotEquals',
  '≤': 'metadataOpLessThanOrEqual',
  '≥': 'metadataOpGreaterThanOrEqual',
  contains: 'metadataOpContains',
  empty: 'metadataOpEmpty',
  'end with': 'metadataOpEndWith',
  in: 'metadataOpIn',
  'not contains': 'metadataOpNotContains',
  'not empty': 'metadataOpNotEmpty',
  'not in': 'metadataOpNotIn',
  'start with': 'metadataOpStartWith',
};

const schemaFields = computed(() =>
  parseMetadataSchema(metadataSchemaJson.value),
);
const fieldOptions = computed(() =>
  schemaFields.value.map((field) => ({
    label: field.description
      ? `${field.key}（${field.description}）`
      : field.key,
    value: field.key,
  })),
);
const operatorOptions = metadataFilterOperators.map((item) => ({
  label: t(`pages.ai.knowledge.${OPERATOR_LABEL_KEYS[item.value]}`),
  value: item.value,
}));
const logicOptions = computed(() => [
  {
    label: t('pages.ai.knowledge.metadataFilterLogicAnd'),
    value: 'and' as const,
  },
  {
    label: t('pages.ai.knowledge.metadataFilterLogicOr'),
    value: 'or' as const,
  },
]);
function valueRequired(op: string): boolean {
  return (
    metadataFilterOperators.find((item) => item.value === op)?.valueRequired ??
    true
  );
}
const filterDraft = ref<MetadataFilterDraft>(createEmptyFilterDraft());
const filterErrors = ref<MetadataFilterError[]>([]);

/** 结构化校验错误 → i18n 文案（键静态可分析，index 为条件的 1 基序号） */
function errorText(error: MetadataFilterError): string {
  const index = error.index + 1;
  switch (error.code) {
    case 'emptyItem':
      return t('pages.ai.knowledge.metadataErrorEmptyItem', { index });
    case 'enumMismatch':
      return t('pages.ai.knowledge.metadataErrorEnumMismatch', {
        allowed: error.allowed,
        index,
        key: error.key,
        received: error.received,
      });
    case 'missingField':
      return t('pages.ai.knowledge.metadataErrorMissingField', { index });
    case 'unknownField':
      return t('pages.ai.knowledge.metadataErrorUnknownField', {
        index,
        key: error.key,
      });
    case 'unsupportedOp':
      return t('pages.ai.knowledge.metadataErrorUnsupportedOp', {
        index,
        op: error.op,
      });
    case 'valueRequired':
      return t('pages.ai.knowledge.metadataErrorValueRequired', {
        index,
        op: error.op,
      });
  }
}
const filterErrorTexts = computed(() => filterErrors.value.map(errorText));

function addFilterCondition() {
  if (schemaFields.value.length === 0) {
    return;
  }
  filterDraft.value.conditions.push({ key: '', op: 'contains', value: '' });
}

function removeFilterCondition(index: number) {
  filterDraft.value.conditions.splice(index, 1);
}

/** 默认召回参数由后端 limits 下发，避免前端硬编码与后端默认值漂移。 */
const defaultTopK = ref(FallbackTopK);
const defaultThreshold = ref(FallbackThreshold);

async function loadPreviewDefaults() {
  try {
    const limits = await aiKnowledgeLimits();
    defaultTopK.value = limits.defaultTopK;
    defaultThreshold.value = limits.defaultThreshold;
    previewTopK.value = limits.defaultTopK;
    previewThreshold.value = limits.defaultThreshold;
  } catch {
    // 拉取失败保留本地兜底默认值，不阻断召回测试。
  }
}

// —— 重排（查询期策略；单库默认取库级配置，多库取全局不预填）——
const rerankTouched = ref(false);
const previewRerankKey = ref<null | string>(
  isSingle.value ? (props.targets[0]?.rerankModelKey ?? null) : null,
);

/** 重排列表加载失败：提示后按「不启用」降级，不阻断召回测试。 */
function handleRerankModelsError(error: unknown) {
  message.warning(
    error instanceof Error
      ? error.message
      : t('pages.ai.knowledge.rerankModelsLoadFailed'),
  );
}

onMounted(() => {
  void loadPreviewDefaults();
});

// 换库/增删库时清掉上一轮结果与筛选，避免把别的库的结果当成本轮命中。
watch(
  () => props.targets.map((target) => target.id).join(','),
  () => {
    previewItems.value = [];
    previewElapsed.value = 0;
    previewTrace.value = null;
    filterDraft.value = createEmptyFilterDraft();
    filterErrors.value = [];
    // 换库后若新目标均不支持查询增强，复位开关，避免沿用上一个库的选择。
    if (!canExpandQuery.value) {
      previewEnableQueryExpansion.value = false;
    }
    if (!rerankTouched.value) {
      // 单库跟随库级配置；多库保留当前选择（含从单库切来时带入的库级默认），避免静默丢失用户已选模型。
      if (isSingle.value) {
        previewRerankKey.value = props.targets[0]?.rerankModelKey ?? null;
      }
    }
  },
);

/**
 * 排序口径唯一来源：平铺与分组都先按分数降序；分组时组间按组内最高分降序。
 * 同一份结果不允许出现两种顺序。
 */
const orderedItems = computed(() =>
  [...previewItems.value].sort((a, b) => b.score - a.score),
);
const groupedItems = computed(() => {
  const groups = new Map<string, AiKnowledgePreviewItem[]>();
  for (const item of orderedItems.value) {
    const key = item.knowledgeName || String(item.knowledgeId);
    const list = groups.get(key);
    if (list) {
      list.push(item);
    } else {
      groups.set(key, [item]);
    }
  }
  return [...groups.entries()]
    .map(([name, items]) => ({ items, name, top: items[0]?.score ?? 0 }))
    .sort((a, b) => b.top - a.top);
});

/** 所选库中存在未就绪（无索引文档）的库：用于空结果归因引导，避免把「还没索引好」误当「没有匹配」。 */
const hasUnreadyLibrary = computed(() =>
  props.targets.some((target) => target.readyCount === 0),
);

/** 结果卡片外观：无原文查看权限时去掉手型与悬停反馈，避免"点了没反应"的误解。 */
const resultCardClass = computed(() => [
  'bg-muted/40 rounded-lg px-3 py-2 transition-colors',
  props.canRead ? 'hover:bg-muted cursor-pointer' : 'cursor-default',
]);

/**
 * 提交前本地校验不可测库（停用 / 向量模型不可用）：后端对任一不可用库整批抛错，
 * 选择阶段与提交阶段双拦截，避免用户做一次必然失败的召回。
 */
function assertTargetsTestable(): boolean {
  const disabled = props.targets.find((target) => target.enabled === false);
  if (disabled) {
    message.error(
      t('pages.ai.knowledge.previewTargetDisabled', { name: disabled.name }),
    );
    return false;
  }
  const modelMissing = props.targets.find(
    (target) => target.embeddingModelUnavailable === true,
  );
  if (modelMissing) {
    message.error(
      `${t('pages.ai.knowledge.previewTargetModelUnavailable')}：${modelMissing.name}`,
    );
    return false;
  }
  return true;
}

async function runPreview() {
  if (props.targets.length === 0) {
    return;
  }
  if (!assertTargetsTestable()) {
    return;
  }
  if (!previewQuery.value.trim()) {
    message.warning(t('pages.ai.knowledge.previewQueryRequired'));
    return;
  }
  const built = buildMetadataFilter(filterDraft.value, schemaFields.value);
  filterErrors.value = built.errors;
  if (built.errors.length > 0) {
    return;
  }
  const metadataFilter: AiMetadataFilter | undefined = isSingle.value
    ? (built.filter ?? undefined)
    : undefined;
  previewLoading.value = true;
  try {
    const result = await aiKnowledgePreview({
      enableQueryExpansion: canExpandQuery.value
        ? previewEnableQueryExpansion.value
        : undefined,
      includeTrace: previewIncludeTrace.value,
      knowledgeIds: knowledgeIds.value,
      query: previewQuery.value.trim(),
      rerankModelKey: previewRerankKey.value || undefined,
      threshold: previewThreshold.value,
      topK: previewTopK.value,
      metadataFilter,
    });
    previewItems.value = result.items;
    previewElapsed.value = result.elapsedMilliseconds;
    previewTrace.value = result.trace ?? null;
  } catch (caught) {
    // 失败即清空上一轮结果与耗时，避免把旧结果误当本轮命中（与换库必清空对称）。
    previewItems.value = [];
    previewElapsed.value = 0;
    previewTrace.value = null;
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.previewFailed'),
    );
  } finally {
    previewLoading.value = false;
  }
}

// —— 分段抽屉（引用定位）——
const previewExporting = ref(false);
async function handleExportPreview() {
  if (
    props.targets.length === 0 ||
    previewItems.value.length === 0 ||
    previewExporting.value
  ) {
    return;
  }
  const built = buildMetadataFilter(filterDraft.value, schemaFields.value);
  filterErrors.value = built.errors;
  if (built.errors.length > 0) {
    return;
  }
  previewExporting.value = true;
  try {
    // 单库与多库走不同端点（C2），载荷口径完全一致。
    const payload = {
      enableQueryExpansion: canExpandQuery.value
        ? previewEnableQueryExpansion.value
        : undefined,
      includeTrace: false,
      knowledgeIds: knowledgeIds.value.map(String),
      query: previewQuery.value.trim(),
      rerankModelKey: previewRerankKey.value || undefined,
      threshold: previewThreshold.value,
      topK: previewTopK.value,
      // 与预览路径完全同构：元数据过滤仅单库生效，多库不携带。
      metadataFilter: isSingle.value ? (built.filter ?? undefined) : undefined,
    };
    const blob = isSingle.value
      ? await aiKnowledgePreviewExport(String(props.targets[0]!.id), payload)
      : await aiKnowledgePreviewExportMulti(payload);
    downloadFileFromBlob({
      fileName: isSingle.value
        ? t('pages.ai.knowledge.exportPreviewFileName', {
            id: props.targets[0]!.id,
          })
        : t('pages.ai.knowledge.exportPreviewMultiFileName', {
            count: props.targets.length,
          }),
      source: blob,
    });
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.exportPreviewFailed'),
    );
  } finally {
    previewExporting.value = false;
  }
}

const chunksOpen = ref(false);
const chunksKnowledgeId = ref('');
const chunksDocumentId = ref<ID | null>(null);
const chunksFileName = ref('');
const chunksFocusId = ref<ID | null>(null);
const chunksFocusKeyword = ref('');

function openChunks(target: {
  chunkId?: ID | null;
  documentId: ID;
  fileName: string;
  keyword?: string;
  knowledgeId: ID;
}) {
  chunksKnowledgeId.value = String(target.knowledgeId);
  chunksDocumentId.value = target.documentId;
  chunksFileName.value = target.fileName;
  chunksFocusId.value = target.chunkId ?? null;
  chunksFocusKeyword.value = target.keyword ?? '';
  chunksOpen.value = true;
}

/** 召回结果点击：无原文读取权限时只保留片段展示并明确告知，不打开分段（避免 403） */
function handlePick(item: AiKnowledgePreviewItem) {
  if (!props.canRead) {
    message.info(t('pages.ai.knowledge.previewNoReadPermission'));
    return;
  }
  openChunks({
    chunkId: item.chunkId,
    documentId: item.documentId,
    fileName: item.fileName,
    keyword: item.snippet
      .replace(/[…\s]+/g, ' ')
      .trim()
      .slice(0, 40),
    knowledgeId: item.knowledgeId,
  });
}
</script>

<template>
  <div class="flex min-h-0 flex-1 flex-col gap-3">
    <div class="bg-muted/40 flex flex-col gap-3 rounded-lg p-3">
      <Input.TextArea
        v-model:value="previewQuery"
        :maxlength="2000"
        :placeholder="$t('pages.ai.knowledge.previewPlaceholder')"
        :rows="3"
      />
      <div class="flex flex-wrap items-center gap-x-4 gap-y-2">
        <label class="flex items-center gap-2">
          <!-- 多库模式 TopK 为融合后总条数，与用户直觉的「每库 K 条」有差异，需显式说明 -->
          <Tooltip
            v-if="!isSingle"
            :title="$t('pages.ai.knowledge.topKHintMulti')"
          >
            <span class="text-muted-foreground border-b border-dashed text-xs">
              {{ $t('pages.ai.knowledge.topKLabel') }}
            </span>
          </Tooltip>
          <span v-else class="text-muted-foreground text-xs">
            {{ $t('pages.ai.knowledge.topKLabel') }}
          </span>
          <InputNumber
            v-model:value="previewTopK"
            class="w-20"
            :max="50"
            :min="1"
            :placeholder="String(defaultTopK)"
          />
        </label>
        <label class="flex items-center gap-2">
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.ai.knowledge.thresholdLabel') }}
          </span>
          <InputNumber
            v-model:value="previewThreshold"
            class="w-24"
            :max="1"
            :min="0"
            :step="0.05"
            :placeholder="String(defaultThreshold)"
          />
        </label>
        <!-- 元数据过滤：跨库模式下键集不一致，直接隐藏并说明原因 -->
        <div v-if="isSingle" class="flex flex-col gap-2">
          <div class="flex flex-wrap items-center gap-2">
            <Tooltip :title="$t('pages.ai.knowledge.metadataFilterLabel')">
              <span
                class="text-muted-foreground border-b border-dashed text-xs"
              >
                {{ $t('pages.ai.knowledge.metadataFilterLabel') }}
              </span>
            </Tooltip>
            <Button
              size="small"
              :disabled="schemaFields.length === 0"
              @click="addFilterCondition"
            >
              {{ $t('pages.ai.knowledge.metadataFilterAddCondition') }}
            </Button>
            <Segmented
              v-if="filterDraft.conditions.length > 0"
              v-model:value="filterDraft.logic"
              :options="logicOptions"
              size="small"
            />
          </div>
          <span
            v-if="schemaFields.length === 0"
            class="text-muted-foreground text-xs"
          >
            {{ $t('pages.ai.knowledge.metadataFilterNoSchema') }}
          </span>
          <div
            v-for="(condition, index) in filterDraft.conditions"
            :key="index"
            class="flex flex-wrap items-center gap-2"
          >
            <Select
              v-model:value="condition.key"
              class="w-48"
              :options="fieldOptions"
              :placeholder="
                $t('pages.ai.knowledge.metadataFilterFieldPlaceholder')
              "
              show-search
              option-filter-prop="label"
            />
            <Select
              v-model:value="condition.op"
              class="w-44"
              :options="operatorOptions"
              :placeholder="
                $t('pages.ai.knowledge.metadataFilterOpPlaceholder')
              "
            />
            <Input
              v-if="valueRequired(condition.op)"
              v-model:value="condition.value"
              allow-clear
              class="w-56"
              :placeholder="
                $t('pages.ai.knowledge.metadataFilterValuePlaceholder')
              "
            />
            <Input
              v-else
              class="w-56"
              disabled
              :placeholder="
                $t('pages.ai.knowledge.metadataFilterValueNotRequired')
              "
            />
            <Button
              size="small"
              type="link"
              danger
              @click="removeFilterCondition(index)"
            >
              {{ $t('pages.ai.knowledge.metadataFilterRemove') }}
            </Button>
          </div>
          <Alert
            v-if="filterErrorTexts.length > 0"
            type="error"
            show-icon
            :message="filterErrorTexts[0]"
          />
        </div>
        <Tooltip
          v-else
          :title="$t('pages.ai.knowledge.previewMetadataMultiDisabled')"
        >
          <span class="text-muted-foreground border-b border-dashed text-xs">
            {{ $t('pages.ai.knowledge.previewMetadataMultiDisabled') }}
          </span>
        </Tooltip>
        <Tooltip :title="$t('pages.ai.knowledge.previewRerankQuotaHint')">
          <span class="text-muted-foreground border-b border-dashed text-xs">
            {{ $t('pages.ai.knowledge.previewRerankLabel') }}
          </span>
        </Tooltip>
        <ModelSelect
          v-model:value="previewRerankKey"
          allow-clear
          class="w-52"
          :placeholder="$t('pages.ai.knowledge.previewRerankPlaceholder')"
          purpose="Rerank"
          source="knowledge"
          @change="rerankTouched = true"
          @error="handleRerankModelsError"
        />
        <Button
          class="ml-2"
          :icon="h(SearchOutlined)"
          :loading="previewLoading"
          type="primary"
          @click="runPreview"
        >
          {{ $t('pages.ai.knowledge.runPreview') }}
        </Button>
        <span
          v-if="canExpandQuery"
          class="text-muted-foreground flex items-center gap-1 text-xs"
        >
          <Tooltip :title="$t('pages.ai.knowledge.queryExpansionHint')">
            <Switch
              v-model:checked="previewEnableQueryExpansion"
              size="small"
            />
          </Tooltip>
          {{ $t('pages.ai.knowledge.queryExpansionLabel') }}
        </span>
        <span class="text-muted-foreground flex items-center gap-1 text-xs">
          <Switch v-model:checked="previewIncludeTrace" size="small" />
          {{ $t('pages.ai.knowledge.showTrace') }}
        </span>
        <span
          v-if="previewElapsed > 0"
          class="text-muted-foreground ml-auto text-xs"
        >
          {{ $t('pages.ai.knowledge.elapsed', { time: previewElapsed }) }}
        </span>
      </div>

      <!-- 召回过程：默认收起；仅当开启开关且确有通道/阶段数据时才出现，避免空区块 -->
      <div
        v-if="
          previewTrace &&
          (previewTrace.channels.length > 0 ||
            previewTrace.stages.length > 0 ||
            previewTrace.coarseTopK != null ||
            previewTrace.knnSecondPassIds != null ||
            termSimilarityEntries.length > 0)
        "
        class="bg-card flex flex-col gap-2 rounded-lg px-3 py-2"
      >
        <div class="flex flex-wrap items-center gap-2">
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.ai.knowledge.channels') }}
          </span>
          <Tooltip
            v-for="channel in previewTrace.channels"
            :key="channel.channel"
            :title="channel.fallbackReason ?? ''"
          >
            <Tag :color="channel.fallbackReason ? 'orange' : 'blue'">
              {{ channel.channel }} · {{ channel.hitCount }}
            </Tag>
          </Tooltip>
        </div>
        <div class="flex flex-wrap items-center gap-2">
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.ai.knowledge.stages') }}
          </span>
          <Tooltip
            v-for="stage in previewTrace.stages"
            :key="stage.stage"
            :title="stage.note ?? ''"
          >
            <Tag :color="stage.note ? 'orange' : 'default'">
              {{ stage.stage }} {{ stage.before }} → {{ stage.after }}
            </Tag>
          </Tooltip>
        </div>
        <div
          v-if="
            previewTrace.coarseTopK != null ||
            previewTrace.knnSecondPassIds != null ||
            termSimilarityEntries.length > 0
          "
          class="text-muted-foreground flex flex-wrap items-center gap-x-3 gap-y-1 text-xs"
        >
          <span v-if="previewTrace.coarseTopK != null">
            {{ $t('pages.ai.knowledge.coarseTopKLabel') }}：{{
              previewTrace.coarseTopK
            }}
          </span>
          <span v-if="previewTrace.knnSecondPassIds != null">
            {{ $t('pages.ai.knowledge.knnSecondPassIdsLabel') }}：{{
              previewTrace.knnSecondPassIds
            }}
          </span>
          <template v-if="termSimilarityEntries.length > 0">
            <span>{{ $t('pages.ai.knowledge.termSimilaritiesLabel') }}</span>
            <Tag
              v-for="entry in termSimilarityEntries"
              :key="entry.id"
              color="default"
            >
              {{ entry.id }} · {{ entry.value }}
            </Tag>
          </template>
        </div>
      </div>
    </div>

    <div class="flex min-h-0 flex-1 flex-col gap-2 overflow-auto">
      <div class="flex items-center justify-between gap-2">
        <span class="text-sm font-medium">
          {{ $t('pages.ai.knowledge.previewResultTitle') }}
        </span>
        <div class="flex items-center gap-2">
          <Segmented
            v-if="!isSingle && previewItems.length > 0"
            v-model:value="groupedView"
            :options="[
              { label: $t('pages.ai.knowledge.groupFlat'), value: false },
              { label: $t('pages.ai.knowledge.groupByLibrary'), value: true },
            ]"
            size="small"
          />
          <Button
            v-if="showExport && previewItems.length > 0"
            size="small"
            :loading="previewExporting"
            @click="handleExportPreview"
          >
            {{ $t('pages.ai.knowledge.exportPreview') }}
          </Button>
          <span
            v-if="previewItems.length > 0"
            class="text-muted-foreground text-xs"
          >
            {{
              $t('pages.ai.knowledge.previewHitCount', {
                count: previewItems.length,
              })
            }}
          </span>
        </div>
      </div>

      <template v-if="groupedView">
        <div
          v-for="group in groupedItems"
          :key="group.name"
          class="flex flex-col gap-1"
        >
          <span class="text-muted-foreground text-xs font-medium">
            {{ group.name }}
          </span>
          <div
            v-for="item in group.items"
            :key="item.chunkId"
            :class="resultCardClass"
            @click="handlePick(item)"
          >
            <div class="flex items-center justify-between gap-2">
              <span class="min-w-0">
                <span
                  v-if="item.documentCode"
                  class="text-muted-foreground block truncate font-mono text-xs"
                >
                  {{ item.documentCode }}
                </span>
                <span class="block truncate text-sm font-medium">
                  {{ item.fileName }}
                </span>
              </span>
              <Tag color="blue">{{ item.score.toFixed(3) }}</Tag>
            </div>
            <div
              class="text-muted-foreground mt-1 line-clamp-3 text-xs whitespace-pre-wrap"
            >
              <HighlightedSnippet
                :ranges="item.highlightRanges"
                :text="item.snippet"
              />
            </div>
            <div
              v-if="item.similarityBreakdown"
              class="text-muted-foreground mt-1 flex flex-wrap gap-x-3 text-xs"
            >
              <span>
                {{ $t('pages.ai.knowledge.similarityTerm') }}
                {{ item.similarityBreakdown.term.toFixed(3) }}
              </span>
              <span>
                {{ $t('pages.ai.knowledge.similarityVector') }}
                {{ item.similarityBreakdown.vector.toFixed(3) }}
              </span>
              <span>
                {{ $t('pages.ai.knowledge.similarityHybrid') }}
                {{ item.similarityBreakdown.hybrid.toFixed(3) }}
              </span>
            </div>
            <div
              v-if="
                item.heading ||
                item.endPosition > item.startPosition ||
                item.page
              "
              class="text-muted-foreground mt-1 flex flex-wrap gap-x-3 text-xs"
            >
              <span v-if="item.heading">
                {{ $t('pages.ai.knowledge.headingLabel') }}{{ item.heading }}
              </span>
              <span v-if="item.endPosition > item.startPosition">
                {{
                  $t('pages.ai.knowledge.positionLabel', {
                    end: item.endPosition,
                    start: item.startPosition,
                  })
                }}
              </span>
              <span v-if="item.page">
                {{ $t('pages.ai.knowledge.pageLabel', { page: item.page }) }}
              </span>
            </div>
          </div>
        </div>
      </template>
      <template v-else>
        <div
          v-for="item in orderedItems"
          :key="item.chunkId"
          :class="resultCardClass"
          @click="handlePick(item)"
        >
          <div class="flex items-center justify-between gap-2">
            <span class="min-w-0">
              <span
                v-if="!isSingle && item.knowledgeName"
                class="text-muted-foreground block truncate text-xs"
              >
                {{ item.knowledgeName }}
              </span>
              <span
                v-if="item.documentCode"
                class="text-muted-foreground block truncate font-mono text-xs"
              >
                {{ item.documentCode }}
              </span>
              <span class="block truncate text-sm font-medium">
                {{ item.fileName }}
              </span>
            </span>
            <Tag color="blue">{{ item.score.toFixed(3) }}</Tag>
          </div>
          <div
            class="text-muted-foreground mt-1 line-clamp-3 text-xs whitespace-pre-wrap"
          >
            <HighlightedSnippet
              :ranges="item.highlightRanges"
              :text="item.snippet"
            />
          </div>
          <div
            v-if="item.similarityBreakdown"
            class="text-muted-foreground mt-1 flex flex-wrap gap-x-3 text-xs"
          >
            <span>
              {{ $t('pages.ai.knowledge.similarityTerm') }}
              {{ item.similarityBreakdown.term.toFixed(3) }}
            </span>
            <span>
              {{ $t('pages.ai.knowledge.similarityVector') }}
              {{ item.similarityBreakdown.vector.toFixed(3) }}
            </span>
            <span>
              {{ $t('pages.ai.knowledge.similarityHybrid') }}
              {{ item.similarityBreakdown.hybrid.toFixed(3) }}
            </span>
          </div>
          <div
            v-if="
              item.heading || item.endPosition > item.startPosition || item.page
            "
            class="text-muted-foreground mt-1 flex flex-wrap gap-x-3 text-xs"
          >
            <span v-if="item.heading">
              {{ $t('pages.ai.knowledge.headingLabel') }}{{ item.heading }}
            </span>
            <span v-if="item.endPosition > item.startPosition">
              {{
                $t('pages.ai.knowledge.positionLabel', {
                  end: item.endPosition,
                  start: item.startPosition,
                })
              }}
            </span>
            <span v-if="item.page">
              {{ $t('pages.ai.knowledge.pageLabel', { page: item.page }) }}
            </span>
          </div>
        </div>
      </template>

      <div
        v-if="previewItems.length === 0"
        class="flex flex-1 items-center justify-center"
      >
        <Empty
          :description="
            previewElapsed > 0 && !previewLoading
              ? hasUnreadyLibrary
                ? $t('pages.ai.knowledge.previewEmptyNoReady')
                : $t('pages.ai.knowledge.noPreview')
              : $t('pages.ai.knowledge.previewIdleHint')
          "
        />
      </div>
    </div>

    <KnowledgeChunksDrawer
      v-model:open="chunksOpen"
      :can-download-original="canRead"
      :can-view-original="canRead"
      :document-id="chunksDocumentId"
      :file-name="chunksFileName"
      :focus-chunk-id="chunksFocusId"
      :focus-keyword="chunksFocusKeyword"
      :knowledge-id="chunksKnowledgeId"
    />
  </div>
</template>
