<script setup lang="ts">
import type {
  AiKnowledgeCatalogDetail,
  AiKnowledgeCatalogDocument,
  AiKnowledgeCatalogItem,
} from '@mud/contracts/ai';

import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { Icon, showToast } from '@/adapters/mobile-ui';
import MudCard from '@/components/MudCard.vue';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudListItem from '@/components/MudListItem.vue';
import MudPage from '@/components/MudPage.vue';
import MudSheet from '@/components/MudSheet.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import {
  dictLabel,
  dictStatusClass,
  findDictOption,
  useDictOptions,
} from '@/utils/dict';
import { errorMessage } from '@/utils/errors';
import {
  useAppEventBus,
  useNetwork,
  useRuntime,
  useSession,
} from '@/utils/inject';
import { aiKnowledgeContentPath, createAiKnowledgeApi } from '@mud/core/ai';
import { DictEnum } from '@mud/foundation';

/**
 * APP「AI 知识库」只读浏览。
 *
 * 本页修复要点：
 * - 权限对齐：后端目录/详情/文档列表只需 `ai:knowledge:apply`（与路由守卫同口径），
 *   只有原文下载要 `ai:knowledge:read`。端上按这两档分别判定：只有 apply 时仍可浏览
 *   目录与文档列表，只是不出下载入口；两者都没有时不发必然 403 的请求，直接给出说明。
 * - 补齐「加载中 / 无权限 / 空 / 失败」四态，失败可重试。
 * - 下载加防重（`downloadingId`），并同时尊重服务端下发的 `canRead`。
 */
const runtime = useRuntime();
const session = useSession();
const network = useNetwork();
const events = useAppEventBus();
const route = useRoute();
const router = useRouter();
const api = createAiKnowledgeApi(runtime.http);

/**
 * 移动端不在此页做分页交互：一次取满服务端上限，
 * 超出部分由后续版本补「加载更多」（PC 端已支持服务端分页）。
 */
const CATALOG_PAGE_SIZE = 100;
const DOCUMENT_PAGE_SIZE = 200;

/** `network.online` 是普通 getter（非响应式），模板里要用事件把变化同步成 ref */
const online = ref(network.online);

const BROWSE_PERMISSION = 'ai:knowledge:apply';
const READ_PERMISSION = 'ai:knowledge:read';
/** 就本库提问只是跳到 AI 对话并带上库作用域，仍以 AI 对话权限为准 */
const ASK_PERMISSION = 'ai:chat:use';

const loading = ref(false);
const loadError = ref('');
const items = ref<AiKnowledgeCatalogItem[]>([]);
const sheetOpen = ref(false);
const activeItem = ref<AiKnowledgeCatalogItem | null>(null);
const detail = ref<AiKnowledgeCatalogDetail | null>(null);
const documents = ref<AiKnowledgeCatalogDocument[]>([]);
const detailLoading = ref(false);
const detailError = ref('');
const downloadingId = ref<null | number | string>(null);
/** 引用回跳定位到的文档：进入页面后自动高亮 */
const highlightDocumentId = ref('');

/** 引用回跳参数：/knowledge?knowledgeId=&documentId= */
const targetKnowledgeId = computed(() => String(route.query.knowledgeId ?? ''));
const targetDocumentId = computed(() => String(route.query.documentId ?? ''));

/** 目录、详情与文档列表都只要求 `ai:knowledge:apply`：无权限时不发请求，直接给出说明 */
const canBrowse = computed(() => session.hasPermission(BROWSE_PERMISSION));
/** 原文下载额外要求 `ai:knowledge:read` */
const canRead = computed(() => session.hasPermission(READ_PERMISSION));
/** 就本库提问：与 AI 对话页同一权限码，无权限时不展示入口 */
const canAskAi = computed(() => session.hasPermission(ASK_PERMISSION));
/**
 * 入口还要满足服务端建作用域的前置：库可读（ReadBit）且至少一个就绪文档，
 * 否则提问只会得到 `scope_unavailable`（PRD-07 §15.2 同口径）。
 */
const canAskLibrary = computed(
  () =>
    canAskAi.value &&
    detail.value?.canRead !== false &&
    (detail.value?.readyDocumentCount ?? 0) > 0,
);
const showSkeleton = computed(
  () => loading.value && items.value.length === 0 && !loadError.value,
);
/** 下载还受服务端逐库判定约束（共享给他人但未授原文读取的库不可下载） */
const canDownload = computed(
  () => canRead.value && detail.value?.canRead !== false,
);

async function load() {
  if (!canBrowse.value) return;
  loading.value = true;
  loadError.value = '';
  try {
    const page = await api.list({ pageNum: 1, pageSize: CATALOG_PAGE_SIZE });
    items.value = page.rows;
  } catch (caught) {
    items.value = [];
    loadError.value = errorMessage(caught, network.online);
  } finally {
    loading.value = false;
  }
}

/** 无权限态的「重新检查」：权限刷新后（例如 app:resume 拉取用户信息）才真正拉数据 */
function recheck() {
  if (!canBrowse.value) {
    showToast({
      message: `仍未获得 ${BROWSE_PERMISSION} 权限`,
      type: 'fail',
    });
    return;
  }
  void load();
}

async function open(item: AiKnowledgeCatalogItem) {
  if (!network.online) {
    showToast({ message: '网络已断开，请恢复连接后重试', type: 'fail' });
    return;
  }
  activeItem.value = item;
  detail.value = null;
  documents.value = [];
  detailError.value = '';
  sheetOpen.value = true;
  detailLoading.value = true;
  try {
    const [nextDetail, nextDocuments] = await Promise.all([
      api.detail(item.id),
      api.documents(item.id, { pageNum: 1, pageSize: DOCUMENT_PAGE_SIZE }),
    ]);
    detail.value = nextDetail;
    documents.value = nextDocuments.rows;
  } catch (caught) {
    detailError.value = errorMessage(caught, network.online);
  } finally {
    detailLoading.value = false;
  }
}

async function download(document: AiKnowledgeCatalogDocument) {
  if (downloadingId.value !== null) return;
  if (!network.online) {
    showToast({ message: '网络已断开，请恢复连接后重试', type: 'fail' });
    return;
  }
  downloadingId.value = document.id;
  try {
    const blob = await runtime.http.get<Blob>(
      aiKnowledgeContentPath(document.knowledgeId, document.id),
      { isTransformResponse: false, responseType: 'blob' },
    );
    const url = URL.createObjectURL(blob);
    const link = window.document.createElement('a');
    link.href = url;
    link.download = document.fileName || '知识文档';
    link.click();
    URL.revokeObjectURL(url);
  } catch (caught) {
    showToast({
      message: errorMessage(caught, network.online),
      type: 'fail',
    });
  } finally {
    downloadingId.value = null;
  }
}

/**
 * OA-09「就本库提问」：带上库作用域跳到 AI 对话页，
 * 不新增接口与权限码——提问链路完全复用对话页的库作用域会话。
 */
function askAboutLibrary() {
  const id = detail.value?.id ?? activeItem.value?.id;
  if (id === undefined || id === null) {
    return;
  }
  void router.push({
    name: 'ai',
    query: {
      knowledgeId: String(id),
      knowledgeName: detail.value?.name ?? activeItem.value?.name ?? '',
    },
  });
}

/** 文档处理状态展示：标签与颜色统一取自字典，缺项回退原值 */
const statusOptions = useDictOptions(DictEnum.AI_KNOWLEDGE_DOC_STATUS);

function statusText(status: string) {
  return dictLabel(statusOptions.value, status);
}

function statusClass(status: string) {
  const listClass = findDictOption(statusOptions.value, status)?.listClass;
  return dictStatusClass(listClass);
}

/**
 * 引用回跳定位：按 query 打开对应知识库，并高亮命中的文档。
 * 定位失败只提示不白屏（库可能已删除、文档可能重建索引或权限变更）。
 */
async function locateFromQuery() {
  const knowledgeId = targetKnowledgeId.value;
  if (!knowledgeId || !canBrowse.value) {
    return;
  }
  const item = items.value.find((entry) => String(entry.id) === knowledgeId);
  if (!item) {
    showToast({
      message: '未找到对应的知识库，可能已被删除或无访问权限',
      type: 'fail',
    });
    return;
  }
  await open(item);
  if (detailError.value) {
    return;
  }
  const documentId = targetDocumentId.value;
  if (!documentId) {
    return;
  }
  const matched = documents.value.some(
    (entry) => String(entry.id) === documentId,
  );
  if (!matched) {
    showToast({
      message: '未找到对应的知识文档，可能已重建索引或权限变更',
      type: 'fail',
    });
    return;
  }
  highlightDocumentId.value = documentId;
  await nextTick();
}

async function bootstrap() {
  await load();
  await locateFromQuery();
}

onMounted(bootstrap);

const removeResume = events.on('app:resume', () => {
  if (loadError.value) void load();
});
const removeNetwork = events.on('network:change', (value) => {
  online.value = value;
  if (value && loadError.value) void load();
});
onBeforeUnmount(() => {
  removeResume();
  removeNetwork();
});
</script>

<template>
  <MudPage back title="AI 知识库">
    <!-- 无权限：明确说明缺哪个权限码，不发必然 403 的请求 -->
    <MudEmptyState
      v-if="!canBrowse"
      description="当前账号没有「知识库浏览」权限（ai:knowledge:apply），无法浏览知识库。请联系管理员在角色权限中授予后重新进入。"
      icon="lock"
      title="无访问权限"
    >
      <template #action>
        <button class="knowledge-retry" type="button" @click="recheck">
          重新检查
        </button>
      </template>
    </MudEmptyState>

    <MudErrorState
      v-else-if="loadError"
      :message="loadError"
      :offline="!online"
      @retry="load"
    />
    <div v-else-if="showSkeleton" class="knowledge-state">
      <MudSkeleton :rows="4" avatar variant="list" />
    </div>
    <MudEmptyState
      v-else-if="items.length === 0"
      description="管理员在后台创建并启用知识库后，这里会显示可浏览的目录。"
      icon="cluster-o"
      title="暂无可用知识库"
    />
    <div v-else class="knowledge-list">
      <MudListItem
        v-for="item in items"
        :key="item.id"
        icon="cluster-o"
        :subtitle="`${item.readyDocumentCount} / ${item.documentCount} 个文档就绪`"
        :title="item.name"
        @click="open(item)"
      />
    </div>

    <MudSheet
      v-model="sheetOpen"
      :title="detail?.name || activeItem?.name || '知识库'"
    >
      <MudErrorState
        v-if="detailError"
        :message="detailError"
        :offline="!online"
        @retry="activeItem && open(activeItem)"
      />
      <div v-else-if="detailLoading" class="knowledge-state">
        <MudSkeleton :rows="4" variant="list" />
      </div>
      <template v-else>
        <p class="knowledge-desc">
          {{ detail?.description || '暂无描述' }}
        </p>
        <button
          v-if="canAskLibrary"
          class="knowledge-ask"
          type="button"
          @click="askAboutLibrary"
        >
          <Icon name="chat-o" size="16" />
          就本库提问
        </button>
        <p v-if="!canDownload" class="knowledge-permission">
          {{
            canRead
              ? '该知识库未授予原文读取权限，仅可浏览目录与文档列表。'
              : '当前账号没有「知识库原文读取」权限（ai:knowledge:read），仅可浏览目录与文档列表。'
          }}
        </p>
        <MudEmptyState
          v-if="documents.length === 0"
          description="文档完成解析与向量化后会出现在这里。"
          icon="description"
          title="还没有可用文档"
        />
        <div v-else class="knowledge-docs">
          <MudCard
            v-for="document in documents"
            :key="document.id"
            class="knowledge-doc"
            :class="{
              'knowledge-doc--highlight':
                String(document.id) === highlightDocumentId,
            }"
            :padded="false"
          >
            <div class="knowledge-doc__row">
              <div class="knowledge-doc__main">
                <p class="knowledge-doc__name">{{ document.fileName }}</p>
                <p class="knowledge-doc__meta">
                  <span
                    class="knowledge-tag"
                    :class="statusClass(document.status)"
                  >
                    {{ statusText(document.status) }}
                  </span>
                  <span>{{ document.chunkCount }} 段</span>
                </p>
              </div>
              <button
                v-if="canDownload && document.canDownloadOriginal === true"
                class="knowledge-download"
                :aria-label="`下载 ${document.fileName}`"
                :disabled="downloadingId === document.id"
                type="button"
                @click="download(document)"
              >
                <Icon
                  :name="downloadingId === document.id ? 'loading' : 'down'"
                  size="18"
                />
                {{ downloadingId === document.id ? '下载中' : '下载' }}
              </button>
            </div>
          </MudCard>
        </div>
      </template>
    </MudSheet>
  </MudPage>
</template>

<style scoped>
.knowledge-state {
  padding: var(--mud-space-4) var(--mud-mobile-page-gutter);
}

.knowledge-list {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  padding: var(--mud-space-3) var(--mud-mobile-page-gutter);
}

.knowledge-retry {
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-5);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.knowledge-desc {
  margin: 0 0 var(--mud-space-3);
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-secondary);
}

.knowledge-ask {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: center;
  width: 100%;
  min-height: var(--mud-mobile-touch-target);
  margin: 0 0 var(--mud-space-3);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border: 0;
  border-radius: var(--mud-radius-md);
}

.knowledge-permission {
  padding: var(--mud-space-2) var(--mud-space-3);
  margin: 0 0 var(--mud-space-3);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
  border-radius: var(--mud-radius-md);
}

.knowledge-docs {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
}

.knowledge-doc__row {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
  padding: var(--mud-space-3) var(--mud-space-4);
}

.knowledge-doc--highlight {
  outline: 2px solid var(--mud-color-primary);
  outline-offset: -1px;
}

.knowledge-doc__main {
  flex: 1;
  min-width: 0;
}

.knowledge-doc__name {
  margin: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  white-space: nowrap;
}

.knowledge-doc__meta {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  margin: var(--mud-space-1) 0 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.knowledge-tag {
  padding: 2px var(--mud-space-2);
  border-radius: var(--mud-radius-full);
}

.knowledge-tag.is-success {
  color: var(--mud-color-success-text);
  background: var(--mud-color-success-soft);
}

.knowledge-tag.is-danger {
  color: var(--mud-color-danger-text);
  background: var(--mud-color-danger-soft);
}

.knowledge-tag.is-warning {
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
}

.knowledge-download {
  display: inline-flex;
  flex-shrink: 0;
  gap: var(--mud-space-1);
  align-items: center;
  justify-content: center;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.knowledge-download:disabled {
  color: var(--mud-color-text-disabled);
  background: var(--mud-color-surface-sunken);
}
</style>
