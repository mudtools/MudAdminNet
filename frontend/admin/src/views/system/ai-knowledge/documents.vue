<script setup lang="ts">
import type {
  AiKnowledge,
  AiKnowledgeWorkspace,
} from '@/api/ai/knowledge/model';

import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { aiKnowledgeWorkspace } from '@/api/ai/knowledge';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { useTabs } from '@/hooks';
import { useI18n } from '@mud/ui/locales';
import { Alert, Button, Empty, Spin, TabPane, Tabs } from 'antdv-next';

import DocumentsPanel from './components/documents-panel.vue';
import GrantsPanel from './components/grants-panel.vue';
import ReferencesPanel from './components/references-panel.vue';
import VerifyPanel from './components/verify-panel.vue';
import KnowledgeGrantsModalComponent from './knowledge-grants-modal.vue';

defineOptions({ name: 'AiKnowledgeDocuments' });

/** 摘要轮询间隔：无活跃文档时停止，页面隐藏时暂停 */
const POLL_INTERVAL = 5000;

const route = useRoute();
const router = useRouter();
const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { hasAccessByCodes } = useAccess();
const { setTabTitle } = useTabs();

const knowledgeId = computed(() => String(route.query.knowledgeId ?? ''));
const invalidId = computed(() => !/^\d+$/.test(knowledgeId.value));
const canOpen = computed(() =>
  hasAccessByCodes(['ai:knowledge:document:list']),
);

const knowledge = ref<AiKnowledgeWorkspace | null>(null);
const loading = ref(false);
const loaded = ref(false);
const activeTab = ref<'documents' | 'grants' | 'references' | 'verify'>(
  'documents',
);
/** 摘要计数变化时自增，驱动文档面板刷新当前页 */
const refreshing = ref(0);

const canPreview = computed(
  () =>
    hasAccessByCodes(['ai:knowledge:query']) &&
    (knowledge.value?.canRead ?? false),
);
const canChat = computed(
  () => hasAccessByCodes(['ai:chat:use']) && knowledge.value?.status === '0',
);

const grantsPanelRef = ref<InstanceType<typeof GrantsPanel>>();

const [KnowledgeGrantsModal, grantsModalApi] = useVbenModal({
  connectedComponent: KnowledgeGrantsModalComponent,
});

/** 授权弹窗保存后：刷新只读摘要 + 同步顶部计数 */
function handleGrantsSaved() {
  grantsPanelRef.value?.reload?.();
  handleChanged();
}

function handleManageGrants() {
  const current = knowledge.value;
  if (!current) {
    return;
  }
  // 授权弹窗只需要 id / name / version 三字段（其余字段不参与渲染）
  grantsModalApi.setData({ record: current as unknown as AiKnowledge }).open();
}

function summarySignature(value: AiKnowledgeWorkspace | null) {
  return value
    ? `${value.documentCount}/${value.readyDocumentCount}/${value.failedDocumentCount}/${value.syncingDocumentCount}`
    : '';
}

/**
 * 拉摘要。
 * - `silent`：不打开首屏 Spin（轮询与操作后同步都用它，避免每 5 秒整页闪烁）
 * - `notifyPanels`：计数变化时通知文档面板刷新当前页（首屏由面板自己取数，不需要通知）
 */
async function loadWorkspace(
  options: { notifyPanels?: boolean; silent?: boolean } = {},
) {
  if (invalidId.value || !canOpen.value) {
    loaded.value = true;
    return;
  }
  if (!options.silent) {
    loading.value = true;
  }
  const previous = summarySignature(knowledge.value);
  try {
    const next = await aiKnowledgeWorkspace(knowledgeId.value);
    knowledge.value = next;
    if (options.notifyPanels && previous !== summarySignature(next)) {
      refreshing.value += 1;
    }
  } catch {
    // 瞬时失败保留上一次快照：轮询抖动不应把已加载的页面打成"不存在"空态
    if (!loaded.value) {
      knowledge.value = null;
    }
  } finally {
    loading.value = false;
    loaded.value = true;
  }
}

// —— 轮询 ——

let timer: number | undefined;

function stopPolling() {
  if (timer) {
    window.clearInterval(timer);
    timer = undefined;
  }
}

async function poll() {
  if (document.visibilityState === 'hidden') {
    return;
  }
  // 轮询静默取数：只在计数变化时让文档面板刷新当前页
  await loadWorkspace({ notifyPanels: true, silent: true });
}

function restartPolling() {
  stopPolling();
  // 无活跃文档即无需轮询（计数由操作后主动刷新）
  if (!knowledge.value || knowledge.value.syncingDocumentCount === 0) {
    return;
  }
  timer = window.setInterval(() => void poll(), POLL_INTERVAL);
}

function handleVisibilityChange() {
  if (document.visibilityState === 'visible') {
    void poll();
  }
}

watch(() => knowledge.value?.syncingDocumentCount, restartPolling);

/** 面板内操作（上传/删除/重索引）后静默同步摘要 */
function handleChanged() {
  void loadWorkspace({ silent: true });
}

// —— 标题与初始化 ——

async function syncTitle() {
  if (!knowledge.value) {
    return;
  }
  // 只传字符串：tabs 会持久化 newTabTitle，ComputedRef 序列化后会失效
  await setTabTitle(
    t('pages.system.aiKnowledge.tabTitle', { name: knowledge.value.name }),
  );
}

watch(
  () => knowledge.value?.name,
  () => void syncTitle(),
);

function backToList() {
  void router.push('/ai/ai-knowledge');
}

onMounted(async () => {
  document.addEventListener('visibilitychange', handleVisibilityChange);
  await loadWorkspace();
  restartPolling();
});

onBeforeUnmount(() => {
  stopPolling();
  document.removeEventListener('visibilitychange', handleVisibilityChange);
});
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :spinning="loading"
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
    >
      <div class="flex h-full min-h-0 flex-col gap-3">
        <!-- 空态矩阵：未指定 / 无权限 / 不存在 -->
        <div v-if="invalidId" class="flex flex-1 items-center justify-center">
          <Empty
            :description="
              $t('pages.system.aiKnowledge.workspaceMissingKnowledge')
            "
          >
            <Button type="primary" @click="backToList">
              {{ $t('pages.system.aiKnowledge.backToList') }}
            </Button>
          </Empty>
        </div>
        <div
          v-else-if="!canOpen"
          class="flex flex-1 items-center justify-center"
        >
          <Empty
            :description="$t('pages.system.aiKnowledge.workspaceNoPermission')"
          />
        </div>
        <div
          v-else-if="loaded && !knowledge"
          class="flex flex-1 items-center justify-center"
        >
          <Empty
            :description="$t('pages.system.aiKnowledge.workspaceNotFound')"
          >
            <Button type="primary" @click="backToList">
              {{ $t('pages.system.aiKnowledge.backToList') }}
            </Button>
          </Empty>
        </div>

        <template v-else-if="knowledge">
          <Alert
            v-if="knowledge.status === '1'"
            :message="$t('pages.system.aiKnowledge.disabledAlert')"
            show-icon
            type="warning"
          />
          <Alert
            v-if="knowledge.failedDocumentCount > 0"
            :message="
              $t('pages.system.aiKnowledge.failedDocsAlert', {
                count: knowledge.failedDocumentCount,
              })
            "
            show-icon
            type="warning"
          />
          <Alert
            v-else-if="knowledge.syncingDocumentCount > 0"
            :message="
              $t('pages.system.aiKnowledge.syncingDocsAlert', {
                count: knowledge.syncingDocumentCount,
              })
            "
            show-icon
            type="info"
          />

          <div class="flex items-center gap-3">
            <span class="text-base font-medium">{{ knowledge.name }}</span>
            <span class="text-muted-foreground text-xs">
              {{ knowledge.embeddingModelKey }} ·
              {{
                $t('pages.system.aiKnowledge.dimension', {
                  count: knowledge.embeddingDimension,
                })
              }}
            </span>
          </div>

          <Tabs v-model:active-key="activeTab" class="min-h-0 flex-1">
            <TabPane
              key="documents"
              :tab="$t('pages.system.aiKnowledge.tabDocuments')"
            >
              <DocumentsPanel
                :knowledge="knowledge"
                :knowledge-id="knowledgeId"
                :refresh-token="refreshing"
                @changed="handleChanged"
              />
            </TabPane>
            <TabPane
              key="references"
              :tab="$t('pages.system.aiKnowledge.tabReferences')"
            >
              <ReferencesPanel
                :can-query="knowledge.canQuery"
                :knowledge-id="knowledgeId"
              />
            </TabPane>
            <TabPane
              key="verify"
              :tab="$t('pages.system.aiKnowledge.tabVerify')"
            >
              <VerifyPanel
                :can-chat="canChat"
                :can-preview="canPreview"
                :can-read="knowledge.canRead"
                :knowledge-id="knowledgeId"
                :knowledge-name="knowledge.name"
                :ready-count="knowledge.readyDocumentCount"
              />
            </TabPane>
            <TabPane
              key="grants"
              :tab="$t('pages.system.aiKnowledge.tabGrants')"
            >
              <GrantsPanel
                ref="grantsPanelRef"
                :can-manage="knowledge.canManage"
                :knowledge-id="knowledgeId"
                @manage="handleManageGrants"
              />
            </TabPane>
          </Tabs>
        </template>
      </div>
    </Spin>

    <KnowledgeGrantsModal @reload="handleGrantsSaved" />
  </Page>
</template>

<style lang="scss" scoped>
/* Tabs 默认不传递高度，文档面板内的 VxeGrid（height:auto）需要完整的高度链 */
:deep(.ant-tabs) {
  display: flex;
  flex-direction: column;
  height: 100%;
}

:deep(.ant-tabs-content-holder) {
  flex: 1;
  min-height: 0;
}

:deep(.ant-tabs-content),
:deep(.ant-tabs-tabpane) {
  height: 100%;
}

/* 文档面板自己管理滚动；其它面板（如召回结果）内容超长时由外层兜底滚动 */
:deep(.ant-tabs-tabpane) {
  overflow: auto;
}
</style>
