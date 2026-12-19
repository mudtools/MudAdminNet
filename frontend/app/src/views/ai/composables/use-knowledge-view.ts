import type {
  AiKnowledgeCatalogDetail,
  AiKnowledgeCatalogDocument,
  AiKnowledgeCatalogItem,
} from '@mud/contracts/ai';

import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { showToast } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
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
 * 移动端「AI 知识库」只读浏览的状态与行为。
 *
 * 权限分两档：目录/详情/文档列表只需 `ai:knowledge:apply`，原文下载额外要
 * `ai:knowledge:read`；两者都没有时不发必然 403 的请求，直接给出说明。
 * 加载中 / 无权限 / 空 / 失败四态齐全，失败可重试；下载按 `downloadingId` 防重，
 * 并同时尊重服务端下发的 `canRead`。
 */
export function useKnowledgeView() {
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
  const targetKnowledgeId = computed(() =>
    String(route.query.knowledgeId ?? ''),
  );
  const targetDocumentId = computed(() => String(route.query.documentId ?? ''));

  /** 目录、详情与文档列表都只要求 `ai:knowledge:apply`：无权限时不发请求，直接给出说明 */
  const canBrowse = computed(() => session.hasPermission(BROWSE_PERMISSION));
  /** 原文下载额外要求 `ai:knowledge:read` */
  const canRead = computed(() => session.hasPermission(READ_PERMISSION));
  /** 就本库提问：与 AI 对话页同一权限码，无权限时不展示入口 */
  const canAskAi = computed(() => session.hasPermission(ASK_PERMISSION));
  /**
   * 入口还要满足服务端建作用域的前置：库可读（ReadBit）且至少一个就绪文档，
   * 否则提问只会得到 `scope_unavailable`。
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
        message: t('pages.app.ai.knowledge.stillNoPermission', {
          permission: BROWSE_PERMISSION,
        }),
        type: 'fail',
      });
      return;
    }
    void load();
  }

  async function open(item: AiKnowledgeCatalogItem) {
    if (!network.online) {
      showToast({
        message: t('pages.app.common.networkOfflineBanner'),
        type: 'fail',
      });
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
      showToast({
        message: t('pages.app.common.networkOfflineBanner'),
        type: 'fail',
      });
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
      link.download =
        document.fileName ||
        t('pages.app.ai.knowledge.downloadFileNameFallback');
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
   * 就本库提问：带上库作用域跳到 AI 对话页，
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
        message: t('pages.app.ai.knowledge.knowledgeNotFound'),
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
        message: t('pages.app.ai.knowledge.documentNotFound'),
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

  return {
    online,
    loading,
    loadError,
    items,
    sheetOpen,
    activeItem,
    detail,
    documents,
    detailLoading,
    detailError,
    downloadingId,
    highlightDocumentId,
    canBrowse,
    canRead,
    canAskLibrary,
    showSkeleton,
    canDownload,
    load,
    recheck,
    open,
    download,
    askAboutLibrary,
    statusText,
    statusClass,
  };
}
