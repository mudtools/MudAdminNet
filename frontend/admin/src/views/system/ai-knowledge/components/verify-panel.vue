<script setup lang="ts">
import type {
  AiKnowledgePreviewItem,
  AiKnowledgePreviewTrace,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import { computed, ref } from 'vue';

import { aiKnowledgePreview } from '@/api/ai/knowledge';
import { useAdminAiPlatform } from '@/views/ai/assistant/platform';
import { AiDialog } from '@mud/ai/views';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Empty,
  Input,
  InputNumber,
  message,
  Switch,
  TabPane,
  Tabs,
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
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const verifyTab = ref(props.canPreview ? 'preview' : 'chat');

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
/** 召回参数：默认值与后端保持一致，自验时可手工调大条数 / 调低阈值 */
const previewTopK = ref(5);
const previewThreshold = ref(0.2);

async function runPreview() {
  if (!previewQuery.value.trim()) {
    message.warning(t('pages.system.aiKnowledge.previewQueryRequired'));
    return;
  }
  previewLoading.value = true;
  try {
    const result = await aiKnowledgePreview({
      includeTrace: previewIncludeTrace.value,
      knowledgeIds: [props.knowledgeId],
      query: previewQuery.value.trim(),
      threshold: previewThreshold.value,
      topK: previewTopK.value,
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
  <div class="flex h-full min-h-0 flex-col">
    <Tabs
      v-if="canPreview || canChat"
      v-model:active-key="verifyTab"
      class="min-h-0 flex-1"
    >
      <TabPane
        v-if="canPreview"
        key="preview"
        :tab="$t('pages.system.aiKnowledge.recallTest')"
      >
        <!-- 左侧查询与参数固定 340px，右侧结果独占剩余空间；窄屏改为上下两块并可滚动 -->
        <div
          class="grid h-full min-h-0 grid-cols-1 gap-3 overflow-auto xl:grid-cols-[340px_minmax(0,1fr)] xl:overflow-hidden"
        >
          <div
            class="bg-card flex min-h-0 flex-col gap-3 overflow-auto rounded-lg border p-3"
          >
            <Input.TextArea
              v-model:value="previewQuery"
              :maxlength="500"
              :placeholder="$t('pages.system.aiKnowledge.previewPlaceholder')"
              :rows="4"
            />
            <div class="grid grid-cols-2 gap-2">
              <label class="flex flex-col gap-1">
                <span class="text-muted-foreground text-xs">
                  {{ $t('pages.system.aiKnowledge.topKLabel') }}
                </span>
                <InputNumber
                  v-model:value="previewTopK"
                  class="w-full"
                  :max="20"
                  :min="1"
                />
              </label>
              <label class="flex flex-col gap-1">
                <span class="text-muted-foreground text-xs">
                  {{ $t('pages.system.aiKnowledge.thresholdLabel') }}
                </span>
                <InputNumber
                  v-model:value="previewThreshold"
                  class="w-full"
                  :max="1"
                  :min="0"
                  :step="0.05"
                />
              </label>
            </div>
            <div class="flex flex-wrap items-center gap-2">
              <Button
                :loading="previewLoading"
                type="primary"
                @click="runPreview"
              >
                {{ $t('pages.system.aiKnowledge.runPreview') }}
              </Button>
              <span
                class="text-muted-foreground flex items-center gap-1 text-xs"
              >
                <Switch v-model:checked="previewIncludeTrace" size="small" />
                {{ $t('pages.system.aiKnowledge.showTrace') }}
              </span>
            </div>
            <div v-if="previewTrace" class="bg-muted/30 rounded-lg px-3 py-2">
              <div class="text-muted-foreground mb-1 text-xs">
                {{ $t('pages.system.aiKnowledge.channels') }}
              </div>
              <div class="flex flex-wrap gap-2">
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
              <div class="text-muted-foreground mt-3 mb-1 text-xs">
                {{ $t('pages.system.aiKnowledge.stages') }}
              </div>
              <div class="flex flex-wrap gap-2">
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

          <div class="bg-card flex min-h-0 flex-col rounded-lg border">
            <div
              class="flex items-center justify-between gap-2 border-b px-3 py-2"
            >
              <span class="text-sm font-medium">
                {{ $t('pages.system.aiKnowledge.previewResultTitle') }}
              </span>
              <span
                v-if="previewElapsed > 0"
                class="text-muted-foreground text-xs"
              >
                {{
                  $t('pages.system.aiKnowledge.elapsed', {
                    time: previewElapsed,
                  })
                }}
              </span>
            </div>
            <div
              v-if="previewItems.length > 0"
              class="min-h-0 flex-1 space-y-2 overflow-auto p-3"
            >
              <div
                v-for="item in previewItems"
                :key="item.chunkId"
                class="bg-muted/40 hover:bg-muted cursor-pointer rounded-lg px-3 py-2 transition-colors"
                @click="handlePick(item)"
              >
                <div class="flex items-center justify-between gap-2">
                  <span class="truncate text-sm font-medium">
                    {{ item.fileName }}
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
            </div>
            <div
              v-else-if="previewElapsed > 0 && !previewLoading"
              class="flex flex-1 items-center justify-center p-3"
            >
              <Empty :description="$t('pages.system.aiKnowledge.noPreview')" />
            </div>
            <div
              v-else
              class="text-muted-foreground flex flex-1 items-center justify-center p-6 text-center text-sm"
            >
              {{ $t('pages.system.aiKnowledge.previewIdleHint') }}
            </div>
          </div>
        </div>
      </TabPane>
      <TabPane
        v-if="canChat"
        key="chat"
        :tab="$t('pages.system.aiKnowledge.chatVerify')"
      >
        <div class="flex h-full min-h-0 flex-col gap-3">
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
      </TabPane>
    </Tabs>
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
