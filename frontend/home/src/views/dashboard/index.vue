<script setup lang="ts">
import type { BusinessApp } from '@/api';
import type { SysMessageVo } from '@/api/system/message';
import type { FlowTaskInfo, StartableDefinition } from '@mud/workflow/core';

import { computed, h, onMounted, ref } from 'vue';
import { useRouter } from 'vue-router';

import { myBusinessApps } from '@/api';
import { getMessageBox } from '@/api/system/message';
import { workflowApiResolver } from '@/api/workflow';
import { BIZ_NAMESPACE } from '@/config';
import {
  BIZ_FORM_START_PATH,
  BIZ_TASK_PATHS,
} from '@/constants/workflow-paths';
import { useUserStore } from '@/stores';
import { ReloadOutlined } from '@antdv-next/icons';
import { parseDate } from '@mud/foundation';
import { AppCard, Page, StatCard } from '@mud/ui/business';
import { useMudI18n } from '@mud/ui/locales';
import {
  openBusinessForm,
  rankFrequentStartables,
  readWorkflowStartUsage,
} from '@mud/workflow/core';
import { StartFlowCard } from '@mud/workflow/views';
import { Alert, Button, Card, Empty, message, Spin, Tag } from 'antdv-next';

const apps = ref<BusinessApp[]>([]);
const pendingTasks = ref<FlowTaskInfo[]>([]);
const startableDefinitions = ref<StartableDefinition[]>([]);
const latestNotices = ref<SysMessageVo[]>([]);
const appError = ref('');
const summaryError = ref('');
const loadingApps = ref(false);
const loadingSummary = ref(false);
const loadingStartable = ref(false);
const startableFailed = ref(false);
const pendingTotal = ref(0);
const unreadTotal = ref(0);
// 手动刷新与首次挂载加载可能交叠：用各加载自的序号丢弃过期响应，避免旧请求回写新状态。
let appsLoadSequence = 0;
let summaryLoadSequence = 0;
let startableLoadSequence = 0;
const router = useRouter();
const userStore = useUserStore();
const { t } = useMudI18n();
const greeting = computed(() => {
  const name =
    userStore.userInfo?.realName ||
    userStore.userInfo?.username ||
    t('pages.home.dashboard.defaultUser');
  return t('pages.home.dashboard.greeting', { name });
});

/** 页头副标题：问候 + 页面用途，与其它业务页保持「说明本页能做什么」的口径 */
const pageDescription = computed(() =>
  t('pages.home.dashboard.pageDescription', { greeting: greeting.value }),
);

/** 首页卡片为刻意的短日期口径，与其它页的分钟精度展示区分 */
function formatTime(value?: null | string) {
  return parseDate(value)?.format('MM-DD HH:mm') ?? '';
}

async function loadApps() {
  const sequence = ++appsLoadSequence;
  loadingApps.value = true;
  appError.value = '';
  try {
    const rows = await myBusinessApps();
    if (sequence !== appsLoadSequence) {
      return;
    }
    apps.value = rows;
  } catch (cause) {
    if (sequence !== appsLoadSequence) {
      return;
    }
    console.error(cause);
    appError.value = t('pages.home.dashboard.errors.apps');
  } finally {
    if (sequence === appsLoadSequence) {
      loadingApps.value = false;
    }
  }
}

async function loadStartable() {
  const sequence = ++startableLoadSequence;
  loadingStartable.value = true;
  startableFailed.value = false;
  try {
    const items = await workflowApiResolver.start.list();
    if (sequence !== startableLoadSequence) {
      return;
    }
    // 与服务端 90 天统计共用同一排序函数；未发起过的流程仍按服务端顺序补足
    startableDefinitions.value = rankFrequentStartables(
      items,
      readWorkflowStartUsage(BIZ_NAMESPACE),
      6,
      true,
    );
  } catch (cause) {
    if (sequence !== startableLoadSequence) {
      return;
    }
    console.error(cause);
    startableDefinitions.value = [];
    startableFailed.value = true;
  } finally {
    if (sequence === startableLoadSequence) {
      loadingStartable.value = false;
    }
  }
}

async function loadSummary() {
  const sequence = ++summaryLoadSequence;
  loadingSummary.value = true;
  summaryError.value = '';
  const [tasks, notices, systemMessages, workflowMessages] =
    await Promise.allSettled([
      workflowApiResolver.task.pageWaiting({ pageNum: 1, pageSize: 5 }),
      getMessageBox({ category: 'notice', pageNum: 1, pageSize: 5 }),
      getMessageBox({ category: 'system', pageNum: 1, pageSize: 1 }),
      getMessageBox({ category: 'workflow', pageNum: 1, pageSize: 1 }),
    ]);

  if (sequence !== summaryLoadSequence) {
    return;
  }
  if (tasks.status === 'fulfilled') {
    pendingTasks.value = tasks.value.rows;
    pendingTotal.value = tasks.value.total;
  } else {
    console.error(tasks.reason);
  }
  if (notices.status === 'fulfilled') {
    latestNotices.value = notices.value.list;
  } else {
    console.error(notices.reason);
  }

  const messageResults = [notices, systemMessages, workflowMessages];
  // 任一分类失败时保留上次未读数，避免部分失败被当作全量清零
  if (messageResults.every((result) => result.status === 'fulfilled')) {
    unreadTotal.value = messageResults.reduce(
      (total, result) => total + Number(result.value.unreadCount ?? 0),
      0,
    );
  }
  summaryError.value =
    tasks.status === 'rejected' ||
    messageResults.some((result) => result.status === 'rejected')
      ? t('pages.home.dashboard.errors.summary')
      : '';
  loadingSummary.value = false;
}

function refreshAll() {
  void loadApps();
  void loadSummary();
  void loadStartable();
}

function parseEntryQuery(raw?: string) {
  if (!raw) {
    return {};
  }
  try {
    const parsed = JSON.parse(raw) as unknown;
    return parsed && typeof parsed === 'object' && !Array.isArray(parsed)
      ? (parsed as Record<string, string>)
      : {};
  } catch {
    return {};
  }
}

function openApp(app: BusinessApp) {
  if (!app.entry?.path) {
    return;
  }
  const resolved = router.resolve(app.entry.path);
  if (resolved.name === 'FallbackNotFound') {
    message.error(t('pages.home.dashboard.errors.appEntry'));
    return;
  }
  void router.push({
    path: resolved.path,
    query: { ...resolved.query, ...parseEntryQuery(app.entry.queryParam) },
  });
}

async function openStart(item: StartableDefinition) {
  const definitionId = String(item.definitionId);
  if (item.formType === 1) {
    const opened = await openBusinessForm(router, {
      definitionId,
      flowCode: item.flowCode,
      formPath: item.formPath ?? '',
      from: 'dashboard',
    });
    if (!opened) {
      message.error(t('pages.home.dashboard.errors.businessForm'));
    }
    return;
  }
  void router
    .push(
      `${BIZ_FORM_START_PATH}?definitionId=${encodeURIComponent(definitionId)}`,
    )
    .catch(() => {
      message.error(t('pages.home.dashboard.errors.startForm'));
    });
}

function openPendingTasks() {
  void router.push(BIZ_TASK_PATHS.waiting).catch(() => {
    message.error(t('pages.home.dashboard.errors.pendingTasks'));
  });
}

function openMessages() {
  void router.push('/messages');
}

onMounted(refreshAll);
</script>

<template>
  <Page
    :description="pageDescription"
    icon="icon-[lucide--layout-dashboard]"
    :title="$t('pages.home.dashboard.title')"
  >
    <template #extra>
      <Button
        :icon="h(ReloadOutlined)"
        :loading="loadingApps || loadingSummary || loadingStartable"
        @click="refreshAll"
      >
        {{ $t('pages.common.refresh') }}
      </Button>
    </template>

    <div class="flex flex-col gap-4">
      <Alert v-if="appError" :message="appError" show-icon type="error" />
      <Alert
        v-if="summaryError"
        :message="summaryError"
        show-icon
        type="warning"
      />

      <section class="grid gap-4 md:grid-cols-3">
        <StatCard
          class="dashboard-stat"
          color="primary"
          :desc="$t('pages.home.dashboard.stats.pendingDesc')"
          icon="icon-[lucide--clipboard-check]"
          :title="$t('pages.home.dashboard.stats.pendingTitle')"
          :value="pendingTotal"
        >
          <template #action>
            <Button type="link" @click="openPendingTasks">
              {{ $t('pages.home.dashboard.stats.pendingAction') }}
            </Button>
          </template>
        </StatCard>
        <StatCard
          class="dashboard-stat"
          color="warning"
          :desc="$t('pages.home.dashboard.stats.unreadDesc')"
          icon="icon-[lucide--bell]"
          :title="$t('pages.home.dashboard.stats.unreadTitle')"
          :value="unreadTotal"
        >
          <template #action>
            <Button type="link" @click="openMessages">
              {{ $t('pages.home.dashboard.stats.unreadAction') }}
            </Button>
          </template>
        </StatCard>
        <StatCard
          class="dashboard-stat"
          color="success"
          :desc="$t('pages.home.dashboard.stats.appsDesc')"
          icon="icon-[lucide--layout-grid]"
          :title="$t('pages.home.dashboard.stats.appsTitle')"
          :value="apps.length"
        />
      </section>

      <Card
        v-if="!startableFailed"
        :title="$t('pages.home.dashboard.startable.title')"
      >
        <template #extra>
          <a @click="router.push(BIZ_TASK_PATHS.start)">
            {{ $t('pages.home.dashboard.startable.all') }}
          </a>
        </template>
        <Spin :spinning="loadingStartable">
          <div
            v-if="!loadingStartable && startableDefinitions.length === 0"
            class="flex min-h-[120px] items-center justify-center"
          >
            <Empty
              :description="$t('pages.home.dashboard.startable.empty')"
              :image="Empty.PRESENTED_IMAGE_SIMPLE"
            />
          </div>
          <div v-else class="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
            <StartFlowCard
              v-for="item in startableDefinitions"
              :key="String(item.definitionId)"
              compact
              :item="item"
              @select="openStart"
            />
          </div>
        </Spin>
      </Card>

      <section class="grid gap-4 xl:grid-cols-2">
        <Card class="h-full" :title="$t('pages.home.dashboard.pending.title')">
          <template #extra>
            <a @click="openPendingTasks">
              {{ $t('pages.home.dashboard.pending.all') }}
            </a>
          </template>
          <Spin :spinning="loadingSummary">
            <div
              v-if="!loadingSummary && pendingTasks.length === 0"
              class="flex min-h-[240px] items-center justify-center"
            >
              <Empty
                :description="$t('pages.home.dashboard.pending.empty')"
                :image="Empty.PRESENTED_IMAGE_SIMPLE"
              />
            </div>
            <div v-else class="flex min-h-[240px] flex-col">
              <button
                v-for="task in pendingTasks"
                :key="task.id"
                type="button"
                class="flex items-center justify-between gap-3 border-b border-[var(--ant-color-border-secondary)] py-3 text-left last:border-b-0"
                @click="openPendingTasks"
              >
                <span class="min-w-0">
                  <span class="block truncate font-medium">
                    {{
                      task.businessTitle ||
                      task.flowName ||
                      $t('pages.home.dashboard.pending.taskFallback')
                    }}
                  </span>
                  <span
                    class="mt-1 block text-sm text-[var(--ant-color-text-secondary)]"
                  >
                    {{
                      task.nodeName ||
                      task.flowCode ||
                      $t('pages.home.dashboard.pending.nodeFallback')
                    }}
                  </span>
                </span>
                <span
                  class="shrink-0 text-xs text-[var(--ant-color-text-secondary)]"
                >
                  {{ formatTime(task.createTime) }}
                </span>
              </button>
            </div>
          </Spin>
        </Card>

        <Card class="h-full" :title="$t('pages.home.dashboard.notices.title')">
          <template #extra>
            <a @click="openMessages">
              {{ $t('pages.home.dashboard.notices.all') }}
            </a>
          </template>
          <Spin :spinning="loadingSummary">
            <div
              v-if="!loadingSummary && latestNotices.length === 0"
              class="flex min-h-[240px] items-center justify-center"
            >
              <Empty
                :description="$t('pages.home.dashboard.notices.empty')"
                :image="Empty.PRESENTED_IMAGE_SIMPLE"
              />
            </div>
            <div v-else class="flex min-h-[240px] flex-col">
              <button
                v-for="notice in latestNotices"
                :key="notice.messageId"
                type="button"
                class="flex items-center justify-between gap-3 border-b border-[var(--ant-color-border-secondary)] py-3 text-left last:border-b-0"
                @click="openMessages"
              >
                <span class="min-w-0">
                  <span class="block truncate font-medium">
                    {{
                      notice.title ||
                      notice.message ||
                      $t('pages.home.dashboard.notices.fallback')
                    }}
                  </span>
                  <span
                    class="mt-1 block text-sm text-[var(--ant-color-text-secondary)]"
                  >
                    {{
                      notice.content ||
                      $t('pages.home.dashboard.notices.contentFallback')
                    }}
                  </span>
                </span>
                <Tag v-if="!notice.isRead" color="red">
                  {{ $t('pages.home.dashboard.notices.unread') }}
                </Tag>
              </button>
            </div>
          </Spin>
        </Card>
      </section>

      <Card :title="$t('pages.home.dashboard.apps.title')">
        <template #extra>
          <Button
            :icon="h(ReloadOutlined)"
            :loading="loadingApps"
            @click="loadApps"
          >
            {{ $t('pages.home.dashboard.apps.refresh') }}
          </Button>
        </template>
        <Spin :spinning="loadingApps">
          <div
            v-if="!loadingApps && apps.length === 0"
            class="flex min-h-[160px] items-center justify-center"
          >
            <Empty
              :description="$t('pages.home.dashboard.apps.empty')"
              :image="Empty.PRESENTED_IMAGE_SIMPLE"
            />
          </div>
          <div v-else class="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
            <AppCard
              v-for="app in apps"
              :key="app.id ?? app.code"
              :description="
                app.description ||
                $t('pages.home.dashboard.apps.descriptionFallback')
              "
              :disabled="!app.entry?.path"
              :title="app.name"
            >
              <template #action>
                <Button
                  type="primary"
                  :disabled="!app.entry?.path"
                  @click="openApp(app)"
                >
                  {{ $t('pages.home.dashboard.apps.enter') }}
                </Button>
              </template>
            </AppCard>
          </div>
        </Spin>
      </Card>
    </div>
  </Page>
</template>

<style scoped>
.dashboard-stat {
  @apply bg-card;
}
</style>
