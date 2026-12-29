<script setup lang="ts">
import type { AiKnowledgeWorkspace } from '@/api/ai/knowledge/model';

import { computed, h, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { aiKnowledgeWorkspace } from '@/api/ai/knowledge';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { useTabs } from '@/hooks';
import {
  ApartmentOutlined,
  ArrowLeftOutlined,
  BookOutlined,
  ExperimentOutlined,
  FileTextOutlined,
  PartitionOutlined,
  RobotOutlined,
  SafetyCertificateOutlined,
} from '@antdv-next/icons';
import { useMudI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Empty,
  Spin,
  TabPane,
  Tabs,
  Tag,
  Tooltip,
} from 'antdv-next';

import KnowledgeGrantsModalComponent from '../components/knowledge-grants-modal.vue';
import CompilePanel from './compile-panel.vue';
import DocumentsPanel from './documents-panel.vue';
import GrantsPanel from './grants-panel.vue';
import PipelinePanel from './pipeline-panel.vue';
import ReferencesPanel from './references-panel.vue';
import VerifyPanel from './verify-panel.vue';

defineOptions({ name: 'AiKnowledgeWorkspace' });

/** 摘要轮询间隔：无活跃文档时停止，页面隐藏时暂停 */
const POLL_INTERVAL = 5000;

const route = useRoute();
const router = useRouter();
const { t } = useMudI18n();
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
const activeTab = ref<
  'compile' | 'documents' | 'grants' | 'pipeline' | 'references' | 'verify'
>('documents');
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
  // 授权弹窗只消费 id 与名称，直接传入当前摘要
  grantsModalApi.setData({ record: current }).open();
}

function summarySignature(value: AiKnowledgeWorkspace | null) {
  if (!value) {
    return '';
  }
  // 进度阶段/百分比不进计数，必须单列进签名：否则索引推进期间计数不变，面板不会刷新。
  const indexing = (value.indexingDocuments ?? [])
    .map(
      (document) =>
        `${document.id}:${document.indexStage}:${document.indexProgress}:${
          document.cancelRequested ? 1 : 0
        }`,
    )
    .join(',');
  return `${value.documentCount}/${value.readyDocumentCount}/${value.failedDocumentCount}/${value.syncingDocumentCount}|${indexing}`;
}

/** 摘要请求令牌：路由切换或重复加载时丢弃过期响应，避免旧库摘要覆盖新库 */
let workspaceToken = 0;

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
  const token = ++workspaceToken;
  if (!options.silent) {
    loading.value = true;
  }
  const previous = summarySignature(knowledge.value);
  try {
    const next = await aiKnowledgeWorkspace(knowledgeId.value);
    if (token !== workspaceToken) {
      return;
    }
    knowledge.value = next;
    if (options.notifyPanels && previous !== summarySignature(next)) {
      refreshing.value += 1;
    }
  } catch {
    if (token !== workspaceToken) {
      return;
    }
    // 瞬时失败保留上一次快照：轮询抖动不应把已加载的页面打成"不存在"空态
    if (!loaded.value) {
      knowledge.value = null;
    }
  } finally {
    if (token === workspaceToken) {
      loading.value = false;
      loaded.value = true;
    }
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
    t('pages.ai.knowledge.tabTitle', { name: knowledge.value.name }),
  );
}

watch(
  () => knowledge.value?.name,
  () => void syncTitle(),
);

function backToList() {
  void router.push('/ai-knowledge/library');
}

// 同一工作台路由切换 knowledgeId 时组件实例被复用：清空旧库状态并重新加载
watch(knowledgeId, () => {
  stopPolling();
  knowledge.value = null;
  loaded.value = false;
  refreshing.value = 0;
  void loadWorkspace().then(restartPolling);
});

onMounted(async () => {
  document.addEventListener('visibilitychange', handleVisibilityChange);
  await loadWorkspace();
  restartPolling();
});

onBeforeUnmount(() => {
  workspaceToken += 1;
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
            :description="$t('pages.ai.knowledge.workspaceMissingKnowledge')"
          >
            <Button
              :icon="h(ArrowLeftOutlined)"
              type="primary"
              @click="backToList"
            >
              {{ $t('pages.ai.knowledge.backToList') }}
            </Button>
          </Empty>
        </div>
        <div
          v-else-if="!canOpen"
          class="flex flex-1 items-center justify-center"
        >
          <Empty
            :description="$t('pages.ai.knowledge.workspaceNoPermission')"
          />
        </div>
        <div
          v-else-if="loaded && !knowledge"
          class="flex flex-1 items-center justify-center"
        >
          <Empty :description="$t('pages.ai.knowledge.workspaceNotFound')">
            <Button
              :icon="h(ArrowLeftOutlined)"
              type="primary"
              @click="backToList"
            >
              {{ $t('pages.ai.knowledge.backToList') }}
            </Button>
          </Empty>
        </div>

        <template v-else-if="knowledge">
          <!-- 库摘要：名称 / 模型 / 四类计数常驻，轮询与面板回调都会刷新这里的数字 -->
          <div
            class="bg-card flex flex-wrap items-center gap-x-4 gap-y-2 rounded-lg border px-4 py-2.5"
          >
            <div class="flex min-w-0 items-center gap-2">
              <BookOutlined class="text-muted-foreground shrink-0 text-base" />
              <span class="truncate text-base font-semibold">
                {{ knowledge.name }}
              </span>
              <span
                v-if="knowledge.status === '1'"
                class="text-xs font-medium text-amber-600"
              >
                {{ $t('pages.ai.knowledge.disabled') }}
              </span>
            </div>
            <span class="text-muted-foreground text-xs">
              {{ knowledge.embeddingModelKey }} ·
              {{
                $t('pages.ai.knowledge.dimension', {
                  count: knowledge.embeddingDimension,
                })
              }}
            </span>
            <Tooltip
              v-if="knowledge.activePipelineName"
              :title="knowledge.activePipelineHash"
            >
              <Tag color="green" class="shrink-0">
                {{
                  $t('pages.ai.knowledge.workspaceActivePipeline', {
                    kind:
                      knowledge.activePipelineKind === 'dsl'
                        ? $t('pages.ai.knowledge.pipelineKindDsl')
                        : $t('pages.ai.knowledge.pipelineKindTemplate'),
                    name: knowledge.activePipelineName,
                  })
                }}
              </Tag>
            </Tooltip>
            <div class="ml-auto flex flex-wrap items-center gap-3 text-xs">
              <span class="text-emerald-600">
                {{
                  $t('pages.ai.knowledge.summaryReady', {
                    total: knowledge.documentCount,
                    ready: knowledge.readyDocumentCount,
                  })
                }}
              </span>
              <span
                v-if="knowledge.syncingDocumentCount > 0"
                class="text-blue-600"
              >
                {{
                  $t('pages.ai.knowledge.summarySyncing', {
                    count: knowledge.syncingDocumentCount,
                  })
                }}
              </span>
              <span
                v-if="knowledge.failedDocumentCount > 0"
                class="text-red-500"
              >
                {{
                  $t('pages.ai.knowledge.summaryFailed', {
                    count: knowledge.failedDocumentCount,
                  })
                }}
              </span>
              <Button
                :icon="h(ArrowLeftOutlined)"
                size="small"
                @click="backToList"
              >
                {{ $t('pages.ai.knowledge.backToList') }}
              </Button>
            </div>
          </div>

          <!-- 只提示当前最需要处理的一种状态，避免多条横幅挤占表格高度 -->
          <Alert
            v-if="knowledge.status === '1'"
            :message="$t('pages.ai.knowledge.disabledAlert')"
            show-icon
            type="warning"
          />
          <Alert
            v-else-if="knowledge.failedDocumentCount > 0"
            :message="
              $t('pages.ai.knowledge.failedDocsAlert', {
                count: knowledge.failedDocumentCount,
              })
            "
            show-icon
            type="warning"
          />
          <Alert
            v-else-if="knowledge.syncingDocumentCount > 0"
            :message="
              $t('pages.ai.knowledge.syncingDocsAlert', {
                count: knowledge.syncingDocumentCount,
              })
            "
            show-icon
            type="info"
          />

          <!--
            Tab 区域整体作为一张白卡：标签栏与所有面板共享同一块底色。
            注意：内边距不能写在 Tabs 上——antd 的 `.ant-tabs{padding:0}` 是非分层样式，
            会压掉 Tailwind 分层里的 px/pt/pb 工具类，因此改由外层容器留白。
          -->
          <div
            class="bg-card flex min-h-0 flex-1 flex-col rounded-lg border px-[15px] pb-[15px]"
          >
            <Tabs v-model:active-key="activeTab" class="min-h-0 flex-1">
              <TabPane
                key="documents"
                :tab="$t('pages.ai.knowledge.tabDocuments')"
              >
                <template #icon><FileTextOutlined /></template>
                <DocumentsPanel
                  :key="knowledgeId"
                  :knowledge="knowledge"
                  :knowledge-id="knowledgeId"
                  :refresh-token="refreshing"
                  @changed="handleChanged"
                />
              </TabPane>
              <TabPane key="compile" :tab="$t('pages.ai.knowledge.tabCompile')">
                <template #icon><ApartmentOutlined /></template>
                <CompilePanel
                  :knowledge-id="knowledgeId"
                  :refresh-token="refreshing"
                  @changed="handleChanged"
                />
              </TabPane>
              <TabPane
                key="pipeline"
                :tab="$t('pages.ai.knowledge.tabPipeline')"
              >
                <template #icon><PartitionOutlined /></template>
                <PipelinePanel
                  :knowledge="knowledge"
                  :refresh-token="refreshing"
                  @changed="handleChanged"
                />
              </TabPane>
              <TabPane
                key="references"
                :tab="$t('pages.ai.knowledge.tabReferences')"
              >
                <template #icon><RobotOutlined /></template>
                <ReferencesPanel
                  :can-query="knowledge.canQuery"
                  :knowledge-id="knowledgeId"
                />
              </TabPane>
              <TabPane key="verify" :tab="$t('pages.ai.knowledge.tabVerify')">
                <template #icon><ExperimentOutlined /></template>
                <VerifyPanel
                  :can-chat="canChat"
                  :can-preview="canPreview"
                  :can-read="knowledge.canRead"
                  :knowledge-id="knowledgeId"
                  :knowledge-name="knowledge.name"
                  :ready-count="knowledge.readyDocumentCount"
                  :rerank-model-key="knowledge.rerankModelKey ?? null"
                  :metadata-schema-json="knowledge.metadataSchemaJson ?? null"
                  :query-expansion-enabled="
                    knowledge.queryExpansionEnabled === true
                  "
                />
              </TabPane>
              <TabPane key="grants" :tab="$t('pages.ai.knowledge.tabGrants')">
                <template #icon><SafetyCertificateOutlined /></template>
                <GrantsPanel
                  ref="grantsPanelRef"
                  :can-manage="knowledge.canManage"
                  :knowledge-id="knowledgeId"
                  @manage="handleManageGrants"
                />
              </TabPane>
            </Tabs>
          </div>
        </template>
      </div>
    </Spin>

    <KnowledgeGrantsModal @reload="handleGrantsSaved" />
  </Page>
</template>

<style lang="scss" scoped>
/**
 * antdv-next 的 Tabs 结构与 antd 5 不同：
 * `.ant-tabs-body-holder` → `.ant-tabs-body` → `.ant-tabs-content`（即每个面板）。
 * 这三层默认都不承载高度，内部 VxeGrid 的 `height:auto` 只能回退到全局 minHeight（180px）。
 * 这里补齐高度链（选择器带子代关系，可同时覆盖嵌套 Tabs）。
 */
:deep(.ant-tabs > .ant-tabs-body-holder) {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

:deep(.ant-tabs > .ant-tabs-body-holder > .ant-tabs-body) {
  display: flex;
  flex: 1 1 auto;
  flex-direction: column;
  min-height: 0;
}

:deep(.ant-tabs > .ant-tabs-body-holder > .ant-tabs-body > .ant-tabs-content) {
  flex: 1 1 auto;
  min-height: 0;

  /* 面板内部各自管理滚动，外层只负责裁切 */
  overflow: hidden;
}

/**
 * 标签栏与面板内容之间固定 5px：antd 默认按 token `horizontalMargin: 0 0 16px 0`
 * 下发，这里用更高优先级的子代选择器直接覆盖（嵌套 Tabs 同样收紧）。
 */
:deep(.ant-tabs-top > .ant-tabs-nav) {
  margin: 0 0 5px;
}
</style>
