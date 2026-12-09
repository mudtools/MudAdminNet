<script setup lang="ts">
import type {
  AiKnowledgePreviewItem,
  AiKnowledgePreviewTrace,
  AiKnowledgeRerankModelOption,
  AiMetadataFilter,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import type {
  MetadataFilterDraft,
  MetadataFilterError,
} from '../metadata-filter';

import { computed, h, onMounted, ref, watch } from 'vue';

import {
  aiKnowledgeLimits,
  aiKnowledgePreview,
  aiKnowledgePreviewExport,
  aiKnowledgeRerankModels,
} from '@/api/ai/knowledge';
import { downloadFileFromBlob } from '@/utils/download';
import { useAdminAiPlatform } from '@/views/ai/assistant/platform';
import { SearchOutlined } from '@antdv-next/icons';
import { AiDialog } from '@mud/ai/views';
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

import KnowledgeChunksDrawer from '../knowledge-chunks-drawer.vue';
import {
  buildMetadataFilter,
  createEmptyFilterDraft,
  metadataFilterOperators,
  parseMetadataSchema,
} from '../metadata-filter';

defineOptions({ name: 'AiKnowledgeVerifyPanel' });

const props = defineProps<{
  canChat: boolean;
  /** 召回测试：需要 ai:knowledge:query + ReadBit */
  canPreview: boolean;
  /** 分段正文需要 ai:knowledge:read + ReadBit */
  canRead: boolean;
  knowledgeId: string;
  knowledgeName: string;
  /** 库级元数据 schema JSON；召回测试条件构造器的字段来源（未声明时为空） */
  metadataSchemaJson?: null | string;
  readyCount: number;
  /** 工作台摘要返回的库级重排模型；作为召回测试下拉的默认值 */
  rerankModelKey?: null | string;
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const verifyTab = ref(props.canPreview ? 'preview' : 'chat');

/** 两种自验模式是并列关系，用分段控件切换，避免与页签栏再铺一层标签 */
const modeOptions = computed(() => [
  ...(props.canPreview
    ? [{ label: t('pages.system.aiKnowledge.recallTest'), value: 'preview' }]
    : []),
  ...(props.canChat
    ? [{ label: t('pages.system.aiKnowledge.chatVerify'), value: 'chat' }]
    : []),
]);

const modeHint = computed(() =>
  verifyTab.value === 'preview'
    ? t('pages.system.aiKnowledge.previewModeHint')
    : t('pages.system.aiKnowledge.chatModeHint'),
);

const chatGate = computed(() => {
  if (!props.canChat) {
    return t('pages.system.aiKnowledge.chatNoPermission');
  }
  if (!props.canRead) {
    return t('pages.system.aiKnowledge.chatNoReadPermission');
  }
  if (props.readyCount === 0) {
    return t('pages.system.aiKnowledge.chatNoReadyDocuments');
  }
  return '';
});

// —— 召回测试 ——

const previewQuery = ref('');
const previewLoading = ref(false);
const previewItems = ref<AiKnowledgePreviewItem[]>([]);
const previewElapsed = ref(0);
const previewIncludeTrace = ref(false);
const previewTrace = ref<AiKnowledgePreviewTrace | null>(null);
/** 召回参数：默认值由后端 limits 下发，自验时可手工调大条数 / 调低阈值 */
const previewTopK = ref(5);
const previewThreshold = ref(0.2);

// —— 元数据过滤条件构造器（PRD-20 F5.3）：字段来自库级 schema，提交前本地校验 ——
/** 操作符展示名 i18n 键映射（纯函数层不输出文案，避免中文硬编码） */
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
  parseMetadataSchema(props.metadataSchemaJson),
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
  label: t(`pages.system.aiKnowledge.${OPERATOR_LABEL_KEYS[item.value]}`),
  value: item.value,
}));
const logicOptions = computed(() => [
  {
    label: t('pages.system.aiKnowledge.metadataFilterLogicAnd'),
    value: 'and' as const,
  },
  {
    label: t('pages.system.aiKnowledge.metadataFilterLogicOr'),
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
      return t('pages.system.aiKnowledge.metadataErrorEmptyItem', { index });
    case 'enumMismatch':
      return t('pages.system.aiKnowledge.metadataErrorEnumMismatch', {
        allowed: error.allowed,
        index,
        key: error.key,
        received: error.received,
      });
    case 'missingField':
      return t('pages.system.aiKnowledge.metadataErrorMissingField', { index });
    case 'unknownField':
      return t('pages.system.aiKnowledge.metadataErrorUnknownField', {
        index,
        key: error.key,
      });
    case 'unsupportedOp':
      return t('pages.system.aiKnowledge.metadataErrorUnsupportedOp', {
        index,
        op: error.op,
      });
    case 'valueRequired':
      return t('pages.system.aiKnowledge.metadataErrorValueRequired', {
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
async function loadPreviewDefaults() {
  try {
    const limits = await aiKnowledgeLimits();
    previewTopK.value = limits.defaultTopK;
    previewThreshold.value = limits.defaultThreshold;
  } catch {
    // 拉取失败保留本地兜底默认值，不阻断召回测试。
  }
}

// —— 重排（查询期策略，默认值来自库配置；清空 = 不启用）——

const rerankModelOptions = ref<AiKnowledgeRerankModelOption[]>([]);
const rerankOptionsLoading = ref(false);
const rerankOptionsLoaded = ref(false);
const rerankTouched = ref(false);
const previewRerankKey = ref<null | string>(props.rerankModelKey ?? null);

const previewRerankOptions = computed(() => {
  const options = rerankModelOptions.value.map((model) => ({
    value: model.modelKey,
    label: `${model.displayName}（${model.modelKey}）${model.enabled ? '' : ` · ${t('pages.system.aiKnowledge.modelDisabled')}`}`,
  }));
  const key = previewRerankKey.value;
  // 已保存但当前不可用（被删除）的模型保留为占位，避免静默清空导致误判。
  if (key && !options.some((option) => option.value === key)) {
    options.push({
      label: t('pages.ai.agent.modelUnavailable', { key }),
      value: key,
    });
  }
  return options;
});

/** 选项在面板首次可用时拉取一次；失败只提示不阻断召回测试。 */
async function ensureRerankOptions() {
  if (rerankOptionsLoaded.value) {
    return;
  }
  rerankOptionsLoaded.value = true;
  rerankOptionsLoading.value = true;
  try {
    rerankModelOptions.value = await aiKnowledgeRerankModels();
  } catch (caught) {
    rerankModelOptions.value = [];
    message.warning(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.rerankModelsLoadFailed'),
    );
  } finally {
    rerankOptionsLoading.value = false;
  }
}

onMounted(() => {
  if (props.canPreview) {
    void ensureRerankOptions();
    void loadPreviewDefaults();
  }
});
watch(
  () => props.canPreview,
  (canPreview) => {
    if (canPreview) {
      void ensureRerankOptions();
    }
  },
);
// 工作台摘要异步返回/轮询刷新时同步默认值；用户手工改选后不再覆盖。
watch(
  () => props.rerankModelKey,
  (key) => {
    if (!rerankTouched.value) {
      previewRerankKey.value = key ?? null;
    }
  },
);

async function runPreview() {
  if (!previewQuery.value.trim()) {
    message.warning(t('pages.system.aiKnowledge.previewQueryRequired'));
    return;
  }
  const built = buildMetadataFilter(filterDraft.value, schemaFields.value);
  filterErrors.value = built.errors;
  if (built.errors.length > 0) {
    return;
  }
  const metadataFilter: AiMetadataFilter | undefined =
    built.filter ?? undefined;
  previewLoading.value = true;
  try {
    const result = await aiKnowledgePreview({
      includeTrace: previewIncludeTrace.value,
      knowledgeIds: [props.knowledgeId],
      query: previewQuery.value.trim(),
      // 清空即不启用；不发送空串，避免后端把空值当显式配置。
      rerankModelKey: previewRerankKey.value || undefined,
      threshold: previewThreshold.value,
      topK: previewTopK.value,
      metadataFilter,
    });
    previewItems.value = result.items;
    previewElapsed.value = result.elapsedMilliseconds;
    previewTrace.value = result.trace ?? null;
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.previewFailed'),
    );
  } finally {
    previewLoading.value = false;
  }
}

// —— 分段抽屉（引用定位）——

/** 导出当前召回参数下的预览结果（PRD-20 F5.4）；没有结果时不展示入口 */
const previewExporting = ref(false);
async function handleExportPreview() {
  if (previewItems.value.length === 0 || previewExporting.value) {
    return;
  }
  const built = buildMetadataFilter(filterDraft.value, schemaFields.value);
  filterErrors.value = built.errors;
  if (built.errors.length > 0) {
    return;
  }
  previewExporting.value = true;
  try {
    const blob = await aiKnowledgePreviewExport(props.knowledgeId, {
      includeTrace: false,
      knowledgeIds: [props.knowledgeId],
      query: previewQuery.value.trim(),
      rerankModelKey: previewRerankKey.value || undefined,
      threshold: previewThreshold.value,
      topK: previewTopK.value,
      metadataFilter: built.filter ?? undefined,
    });
    downloadFileFromBlob({
      fileName: t('pages.system.aiKnowledge.exportPreviewFileName', {
        id: props.knowledgeId,
      }),
      source: blob,
    });
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.exportPreviewFailed'),
    );
  } finally {
    previewExporting.value = false;
  }
}

const chunksOpen = ref(false);
const chunksDocumentId = ref<ID | null>(null);
const chunksFileName = ref('');
const chunksFocusId = ref<ID | null>(null);

/**
 * 引用 → 分段：直接使用召回结果自带的 documentId/fileName，
 * 不再依赖文档列表里能否找到该文档（分页后翻页也不影响定位）。
 */
function openChunks(target: {
  chunkId?: ID | null;
  documentId: ID;
  fileName: string;
}) {
  chunksDocumentId.value = target.documentId;
  chunksFileName.value = target.fileName;
  chunksFocusId.value = target.chunkId ?? null;
  chunksOpen.value = true;
}

/** 召回结果点击：无原文读取权限时只保留片段展示，不打开分段（避免 403） */
function handlePick(item: AiKnowledgePreviewItem) {
  if (!props.canRead) {
    return;
  }
  openChunks({
    chunkId: item.chunkId,
    documentId: item.documentId,
    fileName: item.fileName,
  });
}

const aiPlatform = useAdminAiPlatform();
const panelPlatform = computed(() => ({
  ...aiPlatform,
  openCitationSource: (citation: {
    chunkId: number | string;
    documentId: number | string;
  }) => {
    if (!props.canRead) {
      return;
    }
    openChunks({
      chunkId: citation.chunkId,
      documentId: citation.documentId,
      fileName:
        previewItems.value.find(
          (item) => String(item.documentId) === String(citation.documentId),
        )?.fileName ?? '',
    });
  },
}));
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <template v-if="canPreview || canChat">
      <!-- 模式切换 + 一句话说明用途，替代原来嵌套的第二层标签栏 -->
      <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
        <Segmented
          v-if="modeOptions.length > 1"
          v-model:value="verifyTab"
          :options="modeOptions"
          size="small"
        />
        <span v-else class="text-sm font-medium">{{
          modeOptions[0]?.label
        }}</span>
        <span class="text-muted-foreground text-xs">{{ modeHint }}</span>
      </div>

      <!--
        召回测试：查询区在上、结果区占满剩余高度。
        两种模式都用 v-show 保持挂载：切换时不丢召回结果，也不会重建问答会话。
      -->
      <div
        v-show="verifyTab === 'preview'"
        class="flex min-h-0 flex-1 flex-col gap-3"
      >
        <div class="bg-muted/40 flex flex-col gap-3 rounded-lg p-3">
          <Input.TextArea
            v-model:value="previewQuery"
            :maxlength="500"
            :placeholder="$t('pages.system.aiKnowledge.previewPlaceholder')"
            :rows="3"
          />
          <div class="flex flex-wrap items-center gap-x-4 gap-y-2">
            <label class="flex items-center gap-2">
              <span class="text-muted-foreground text-xs">
                {{ $t('pages.system.aiKnowledge.topKLabel') }}
              </span>
              <InputNumber
                v-model:value="previewTopK"
                class="w-20"
                :max="20"
                :min="1"
              />
            </label>
            <label class="flex items-center gap-2">
              <span class="text-muted-foreground text-xs">
                {{ $t('pages.system.aiKnowledge.thresholdLabel') }}
              </span>
              <InputNumber
                v-model:value="previewThreshold"
                class="w-24"
                :max="1"
                :min="0"
                :step="0.05"
              />
            </label>
            <!-- 元数据过滤条件构造器：字段/操作符来自库级 schema，提交前本地校验 -->
            <div class="flex flex-col gap-2">
              <div class="flex flex-wrap items-center gap-2">
                <Tooltip
                  :title="$t('pages.system.aiKnowledge.metadataFilterLabel')"
                >
                  <span
                    class="text-muted-foreground border-b border-dashed text-xs"
                  >
                    {{ $t('pages.system.aiKnowledge.metadataFilterLabel') }}
                  </span>
                </Tooltip>
                <Button
                  size="small"
                  :disabled="schemaFields.length === 0"
                  @click="addFilterCondition"
                >
                  {{
                    $t('pages.system.aiKnowledge.metadataFilterAddCondition')
                  }}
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
                {{ $t('pages.system.aiKnowledge.metadataFilterNoSchema') }}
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
                    $t(
                      'pages.system.aiKnowledge.metadataFilterFieldPlaceholder',
                    )
                  "
                  show-search
                  option-filter-prop="label"
                />
                <Select
                  v-model:value="condition.op"
                  class="w-44"
                  :options="operatorOptions"
                  :placeholder="
                    $t('pages.system.aiKnowledge.metadataFilterOpPlaceholder')
                  "
                />
                <Input
                  v-if="valueRequired(condition.op)"
                  v-model:value="condition.value"
                  allow-clear
                  class="w-56"
                  :placeholder="
                    $t(
                      'pages.system.aiKnowledge.metadataFilterValuePlaceholder',
                    )
                  "
                />
                <Input
                  v-else
                  class="w-56"
                  disabled
                  :placeholder="
                    $t(
                      'pages.system.aiKnowledge.metadataFilterValueNotRequired',
                    )
                  "
                />
                <Button
                  size="small"
                  type="link"
                  danger
                  @click="removeFilterCondition(index)"
                >
                  {{ $t('pages.system.aiKnowledge.metadataFilterRemove') }}
                </Button>
              </div>
              <Alert
                v-if="filterErrorTexts.length > 0"
                type="error"
                show-icon
                :message="filterErrorTexts[0]"
              />
            </div>
            <label class="flex items-center gap-2">
              <Tooltip
                :title="$t('pages.system.aiKnowledge.previewRerankQuotaHint')"
              >
                <span
                  class="text-muted-foreground border-b border-dashed text-xs"
                >
                  {{ $t('pages.system.aiKnowledge.previewRerankLabel') }}
                </span>
              </Tooltip>
              <Select
                v-model:value="previewRerankKey"
                allow-clear
                class="w-52"
                :loading="rerankOptionsLoading"
                :options="previewRerankOptions"
                :placeholder="
                  $t('pages.system.aiKnowledge.previewRerankPlaceholder')
                "
                show-search
                option-filter-prop="label"
                @change="rerankTouched = true"
              />
            </label>
            <Button
              class="ml-2"
              :icon="h(SearchOutlined)"
              :loading="previewLoading"
              type="primary"
              @click="runPreview"
            >
              {{ $t('pages.system.aiKnowledge.runPreview') }}
            </Button>
            <span class="text-muted-foreground flex items-center gap-1 text-xs">
              <Switch v-model:checked="previewIncludeTrace" size="small" />
              {{ $t('pages.system.aiKnowledge.showTrace') }}
            </span>
            <span
              v-if="previewElapsed > 0"
              class="text-muted-foreground ml-auto text-xs"
            >
              {{
                $t('pages.system.aiKnowledge.elapsed', {
                  time: previewElapsed,
                })
              }}
            </span>
          </div>

          <!-- 召回过程：默认收起，开启开关且返回 trace 时才出现 -->
          <div
            v-if="previewTrace"
            class="bg-card flex flex-col gap-2 rounded-lg px-3 py-2"
          >
            <div class="flex flex-wrap items-center gap-2">
              <span class="text-muted-foreground text-xs">
                {{ $t('pages.system.aiKnowledge.channels') }}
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
                {{ $t('pages.system.aiKnowledge.stages') }}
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
          </div>
        </div>

        <div class="flex min-h-0 flex-1 flex-col gap-2 overflow-auto">
          <div class="flex items-center justify-between gap-2">
            <span class="text-sm font-medium">
              {{ $t('pages.system.aiKnowledge.previewResultTitle') }}
            </span>
            <div class="flex items-center gap-2">
              <Button
                v-if="previewItems.length > 0"
                size="small"
                :loading="previewExporting"
                @click="handleExportPreview"
              >
                {{ $t('pages.system.aiKnowledge.exportPreview') }}
              </Button>
              <span
                v-if="previewItems.length > 0"
                class="text-muted-foreground text-xs"
              >
                {{
                  $t('pages.system.aiKnowledge.previewHitCount', {
                    count: previewItems.length,
                  })
                }}
              </span>
            </div>
          </div>
          <div
            v-for="item in previewItems"
            :key="item.chunkId"
            class="bg-muted/40 hover:bg-muted cursor-pointer rounded-lg px-3 py-2 transition-colors"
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
              {{ item.snippet }}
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
                {{ $t('pages.system.aiKnowledge.headingLabel')
                }}{{ item.heading }}
              </span>
              <span v-if="item.endPosition > item.startPosition">
                {{
                  $t('pages.system.aiKnowledge.positionLabel', {
                    end: item.endPosition,
                    start: item.startPosition,
                  })
                }}
              </span>
              <span v-if="item.page">
                {{
                  $t('pages.system.aiKnowledge.pageLabel', {
                    page: item.page,
                  })
                }}
              </span>
            </div>
          </div>
          <div
            v-if="previewItems.length === 0"
            class="flex flex-1 items-center justify-center"
          >
            <Empty
              :description="
                previewElapsed > 0 && !previewLoading
                  ? $t('pages.system.aiKnowledge.noPreview')
                  : $t('pages.system.aiKnowledge.previewIdleHint')
              "
            />
          </div>
        </div>
      </div>

      <!-- 问答自验：整块交给 AI 对话组件，撑满剩余高度 -->
      <div
        v-show="verifyTab === 'chat'"
        class="flex min-h-0 flex-1 flex-col gap-3"
      >
        <Alert v-if="chatGate" :message="chatGate" show-icon type="warning" />
        <div v-else class="min-h-0 flex-1">
          <AiDialog
            embedded
            :knowledge-base-id="knowledgeId"
            :platform="panelPlatform"
            :scope-name="knowledgeName"
            :show-session-sidebar="false"
          />
        </div>
      </div>
    </template>

    <div v-else class="flex flex-1 items-center justify-center">
      <Empty :description="$t('pages.system.aiKnowledge.verifyNoPermission')" />
    </div>

    <KnowledgeChunksDrawer
      v-model:open="chunksOpen"
      :document-id="chunksDocumentId"
      :file-name="chunksFileName"
      :focus-chunk-id="chunksFocusId"
      :knowledge-id="knowledgeId"
    />
  </div>
</template>
