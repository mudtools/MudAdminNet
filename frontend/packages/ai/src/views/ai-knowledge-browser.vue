<script setup lang="ts">
import type { ID } from '@mud/contracts';
import type { AiKnowledgeCatalogDocument } from '@mud/contracts/ai';
import type { AiKnowledgeApi } from '@mud/core/ai';

import type { AiDialogPlatform } from './types';

import { computed, onMounted, ref, watch } from 'vue';

import { formatDate } from '@mud/foundation';
import { Button, Empty, Spin, Tag, Tooltip } from 'antdv-next';

import { sameId } from './ai-knowledge/helpers';
import { useKnowledgeCatalog } from './ai-knowledge/use-knowledge-catalog';
import { useKnowledgeDocuments } from './ai-knowledge/use-knowledge-documents';
import KnowledgeAskDrawer from './components/knowledge-ask-drawer.vue';
import KnowledgeCatalogSidebar from './components/knowledge-catalog-sidebar.vue';
import KnowledgeDocumentTable from './components/knowledge-document-table.vue';

/**
 * 业务端只读知识库浏览器（PC）。
 * 只负责展示、下载与库内问答入口，不读应用单例；数据、权限与对话平台由调用方注入。
 *
 * 状态口径：
 * - 浏览（目录/详情/文档列表）只需菜单权限 `ai:knowledge:apply`，由 `canBrowse` 注入；
 * - 原文下载额外要求 `ai:knowledge:read`，由 `downloadDocument` 是否注入决定；
 * - 库内问答要求 `ai:chat:use` + 注入 `chatPlatform`，作用域恒为当前单库；
 * - 单个知识库是否可下载还受服务端 `canRead` 裁决（共享但未授原文读取的库不可下载）；
 * - 服务端只允许下载已就绪文档，未就绪行不展示下载入口。
 */
const props = withDefaults(
  defineProps<{
    api: AiKnowledgeApi;
    /** 是否具备浏览能力（`ai:knowledge:apply`）；false 时不发必然 403 的请求 */
    canBrowse?: boolean;
    /** 是否可发起库内问答（`ai:chat:use`）；缺省视为可用，实际还要求注入 `chatPlatform` */
    canChat?: boolean;
    /** 行级下载能力；缺省视为不可下载 */
    canDownload?: (document: AiKnowledgeCatalogDocument) => boolean;
    /** 库内问答平台能力；缺省不展示提问入口 */
    chatPlatform?: AiDialogPlatform;
    /** 原文下载；缺省不展示下载入口 */
    downloadDocument?: (document: AiKnowledgeCatalogDocument) => Promise<void>;
    /** 引用回跳目标文档：选中知识库后翻到所在页并高亮 */
    focusDocumentId?: ID | null;
    /** 引用回跳目标知识库：加载后优先选中该项 */
    focusKnowledgeId?: ID | null;
  }>(),
  { canBrowse: true, canChat: true },
);

const {
  appliedKeyword,
  handleKeywordInput,
  handleSearchEnter,
  items,
  keyword,
  load: loadCatalog,
  loadError,
  loading,
  loadMore,
  placeholderText,
  selectedId,
  total,
} = useKnowledgeCatalog(props.api, props, { reload: () => load() });

const {
  detail,
  detailError,
  detailLoading,
  documentPage,
  documents,
  documentsError,
  documentsLoading,
  documentTotal,
  download,
  downloadReady,
  downloadingId,
  handleTableChange,
  highlightDocumentId,
  loadDocumentPage,
  resetDetail,
  retryDocuments,
  select,
} = useKnowledgeDocuments(props.api, props, selectedId);

/** 库内问答抽屉 */
const askOpen = ref(false);
const askTarget = ref<null | { id: ID; name: string }>(null);

const activeItem = computed(
  () => items.value.find((item) => item.id === selectedId.value) ?? null,
);

/** 提问入口三态门禁：无对话能力 / 无就绪文档 / 可用，文案互不相同 */
const askGate = computed(() => {
  if (!props.chatPlatform) {
    return { ok: false, reason: '当前端未接入 AI 对话，暂不能提问' };
  }
  if (!props.canChat) {
    return { ok: false, reason: '当前账号没有「AI 对话」权限（ai:chat:use）' };
  }
  if (!detail.value) {
    return { ok: false, reason: '知识库信息加载中' };
  }
  if (detail.value.readyDocumentCount === 0) {
    return { ok: false, reason: '暂无已就绪文档，请等待索引完成' };
  }
  // 服务端按 ReadBit 构造作用域：不可读的库直接提问只会拿到 scope_unavailable
  if (detail.value.canRead === false) {
    return { ok: false, reason: '当前知识库未授予原文读取权限，暂时无法问答' };
  }
  return { ok: true, reason: '仅检索当前知识库' };
});

/**
 * 面板专用平台：点引用先关面板，再交给平台回跳当前库文档，
 * 形成「答案 → 原文定位」闭环而不叠加两层浮层。
 */
const askPlatform = computed<AiDialogPlatform | undefined>(() => {
  const base = props.chatPlatform;
  if (!base) {
    return undefined;
  }
  return {
    ...base,
    openCitationSource: (citation) => {
      askOpen.value = false;
      base.openCitationSource?.(citation);
    },
  };
});

async function load() {
  const target = await loadCatalog();
  // 过期响应不触碰当前详情，避免旧请求把新选中项清空
  if (target === undefined) {
    return;
  }
  if (target) {
    await select(target, true);
  } else {
    resetDetail();
  }
}

/** 同一页面内从对话跳到另一条引用时，路由 query 变化要重新定位 */
async function applyFocusChange(nextKnowledgeId: ID | null) {
  if (sameId(nextKnowledgeId, selectedId.value) && selectedId.value !== null) {
    // 库未变、文档变了：回到第一页并按 focusDocumentId 重新定位
    await loadDocumentPage(1);
    return;
  }
  const matched = items.value.find((item) => sameId(item.id, nextKnowledgeId));
  if (matched) {
    await select(matched, true);
  } else {
    await load();
  }
}

/** 打开库内问答：作用域锁定当前库，不复用智能体绑定关系 */
function openAsk() {
  if (!askGate.value.ok || !detail.value) {
    return;
  }
  askTarget.value = { id: detail.value.id, name: detail.value.name };
  askOpen.value = true;
}

watch(
  () => [props.focusKnowledgeId, props.focusDocumentId],
  () => {
    void applyFocusChange(props.focusKnowledgeId ?? null);
  },
);

onMounted(load);
</script>

<template>
  <div class="flex min-h-0 flex-1 flex-col">
    <!-- 无浏览权限：直接给说明，不发必然 403 的请求 -->
    <div
      v-if="!props.canBrowse"
      class="bg-card border-border flex min-h-0 flex-1 items-center justify-center rounded-lg border"
    >
      <Empty
        description="当前账号没有「知识库浏览」权限（ai:knowledge:apply），请联系管理员在角色权限中授予后重新进入"
      >
        <template #image>
          <span
            class="icon-[lucide--lock] text-muted-foreground size-10"
          ></span>
        </template>
      </Empty>
    </div>

    <div v-else class="flex min-h-0 flex-1 gap-3">
      <KnowledgeCatalogSidebar
        :applied-keyword="appliedKeyword"
        :error="loadError"
        :items="items"
        :keyword="keyword"
        :loading="loading"
        :selected-id="selectedId"
        :total="total"
        @keyword-input="handleKeywordInput"
        @load-more="loadMore"
        @refresh="load"
        @search-enter="handleSearchEnter"
        @select="select"
      />

      <section
        class="bg-card border-border flex min-h-0 min-w-0 flex-1 flex-col overflow-hidden rounded-lg border"
      >
        <template v-if="detailError">
          <div class="flex min-h-0 flex-1 items-center justify-center">
            <Empty
              :description="detailError"
              :image="Empty.PRESENTED_IMAGE_SIMPLE"
            >
              <Button size="small" @click="activeItem && select(activeItem)">
                重试
              </Button>
            </Empty>
          </div>
        </template>

        <template v-else-if="detail || detailLoading">
          <div
            class="border-border flex shrink-0 flex-col gap-2 border-b px-4 py-3"
          >
            <div class="flex min-w-0 items-center gap-2">
              <span
                class="icon-[lucide--library] text-primary size-4 shrink-0"
              ></span>
              <h3 class="min-w-0 truncate text-base font-semibold">
                {{ detail?.name || activeItem?.name || '知识库' }}
              </h3>
              <div class="ml-auto flex shrink-0 items-center gap-2">
                <Tag v-if="!downloadReady">仅浏览</Tag>
                <Tooltip :title="askGate.reason">
                  <Button
                    :disabled="!askGate.ok"
                    size="small"
                    type="primary"
                    @click="openAsk"
                  >
                    向本库提问
                  </Button>
                </Tooltip>
              </div>
            </div>
            <p
              class="text-muted-foreground truncate text-xs"
              :title="detail?.description || activeItem?.description || ''"
            >
              {{ detail?.description || activeItem?.description || '暂无描述' }}
            </p>
            <div
              v-if="detail"
              class="text-muted-foreground flex flex-wrap items-center gap-x-3 gap-y-1 text-xs"
            >
              <span>文档 {{ detail.documentCount }}</span>
              <span class="text-emerald-600">
                可用 {{ detail.readyDocumentCount }}
              </span>
              <span v-if="detail.syncingDocumentCount > 0">
                处理中 {{ detail.syncingDocumentCount }}
              </span>
              <span v-if="detail.failedDocumentCount > 0" class="text-red-500">
                失败 {{ detail.failedDocumentCount }}
              </span>
              <span v-if="detail.updateTime" class="ml-auto">
                更新于 {{ formatDate(detail.updateTime, 'YYYY-MM-DD HH:mm') }}
              </span>
            </div>
            <p
              v-if="detail && !downloadReady"
              class="bg-muted text-muted-foreground rounded-md px-2 py-1 text-xs"
            >
              当前知识库未授予原文下载权限，仅可浏览目录与文档列表。
            </p>
          </div>

          <div class="min-h-0 flex-1 overflow-y-auto p-3">
            <div
              v-if="detailLoading && documents.length === 0"
              class="flex min-h-[280px] items-center justify-center"
            >
              <Spin />
            </div>
            <KnowledgeDocumentTable
              v-else
              :can-download="props.canDownload"
              :documents="documents"
              :documents-error="documentsError"
              :documents-loading="documentsLoading"
              :downloading-id="downloadingId"
              :download-ready="downloadReady"
              :highlight-document-id="highlightDocumentId"
              :page="documentPage"
              :total="documentTotal"
              @download="download"
              @page-change="(page) => handleTableChange({ current: page })"
              @retry="retryDocuments"
            />
          </div>
        </template>

        <div v-else class="flex min-h-0 flex-1 items-center justify-center">
          <Empty
            :description="placeholderText"
            :image="Empty.PRESENTED_IMAGE_SIMPLE"
          />
        </div>
      </section>
    </div>

    <KnowledgeAskDrawer
      :open="askOpen"
      :platform="askPlatform"
      :target="askTarget"
      @update:open="askOpen = $event"
    />
  </div>
</template>
