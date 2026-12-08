<script setup lang="ts">
import type {
  AiKnowledgePreviewItem,
  AiKnowledgePreviewTrace,
  AiKnowledgeRerankModelOption,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import { computed, h, onMounted, ref, watch } from 'vue';

import {
  aiKnowledgeLimits,
  aiKnowledgePreview,
  aiKnowledgeRerankModels,
} from '@/api/ai/knowledge';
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

defineOptions({ name: 'AiKnowledgeVerifyPanel' });

const props = defineProps<{
  canChat: boolean;
  /** 召回测试：需要 ai:knowledge:query + ReadBit */
  canPreview: boolean;
  /** 分段正文需要 ai:knowledge:read + ReadBit */
  canRead: boolean;
  knowledgeId: string;
  knowledgeName: string;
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
/** 元数据过滤 JSON（可选，高级）；留空不过滤 */
const previewMetadataFilterJson = ref('');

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
  previewLoading.value = true;
  try {
    let metadataFilter;
    const rawFilter = previewMetadataFilterJson.value.trim();
    if (rawFilter) {
      try {
        metadataFilter = JSON.parse(rawFilter);
      } catch {
        message.error(t('pages.system.aiKnowledge.previewMetadataInvalid'));
        return;
      }
    }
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
            <label class="flex items-center gap-2">
              <Tooltip
                :title="$t('pages.system.aiKnowledge.metadataFilterLabel')"
              >
                <span
                  class="text-muted-foreground border-b border-dashed text-xs"
                >
                  {{ $t('pages.system.aiKnowledge.metadataFilterLabel') }}
                </span>
              </Tooltip>
              <Input
                v-model:value="previewMetadataFilterJson"
                class="w-72"
                allow-clear
                :placeholder="
                  $t('pages.system.aiKnowledge.metadataFilterPlaceholder')
                "
              />
            </label>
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
