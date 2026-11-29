<script setup lang="ts">
import type { BusinessApp } from '@/api';
import type { SysMessageVo } from '@/api/system/message';
import type { FlowTaskInfo, StartableDefinition } from '@mud/workflow/core';

import { computed, onMounted, ref } from 'vue';
import { useRouter } from 'vue-router';

import { myBusinessApps } from '@/api';
import { getMessageBox } from '@/api/system/message';
import { workflowApiResolver } from '@/api/workflow';
import { BIZ_NAMESPACE } from '@/config';
import { useUserStore } from '@/stores';
import { AppCard, Page, StatCard } from '@mud/ui/business';
import {
  openBusinessForm,
  rankStartableDefinitions,
  readWorkflowStartUsage,
} from '@mud/workflow/core';
import { Alert, Button, Card, Empty, message, Spin, Tag } from 'antdv-next';
import dayjs from 'dayjs';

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
const router = useRouter();
const userStore = useUserStore();
const greeting = computed(
  () =>
    `您好，${userStore.userInfo?.realName || userStore.userInfo?.username || '用户'}`,
);

/** 页头副标题：问候 + 页面用途，与其它业务页保持「说明本页能做什么」的口径 */
const pageDescription = computed(
  () => `${greeting.value}，这里汇总您的待办任务、最新公告与可用应用`,
);

function formatTime(value?: null | string) {
  if (!value) {
    return '';
  }
  const date = dayjs(value);
  return date.isValid() ? date.format('MM-DD HH:mm') : '';
}

async function loadApps() {
  loadingApps.value = true;
  appError.value = '';
  try {
    apps.value = await myBusinessApps();
  } catch (cause) {
    console.error(cause);
    appError.value = '应用目录加载失败，请稍后重试。';
  } finally {
    loadingApps.value = false;
  }
}

async function loadStartable() {
  loadingStartable.value = true;
  startableFailed.value = false;
  try {
    const items = await workflowApiResolver.start.list();
    startableDefinitions.value = rankStartableDefinitions(
      items,
      readWorkflowStartUsage(BIZ_NAMESPACE),
    );
  } catch (cause) {
    console.error(cause);
    startableDefinitions.value = [];
    startableFailed.value = true;
  } finally {
    loadingStartable.value = false;
  }
}

async function loadSummary() {
  loadingSummary.value = true;
  summaryError.value = '';
  const [tasks, notices, systemMessages, workflowMessages] =
    await Promise.allSettled([
      workflowApiResolver.task.pageWaiting({ pageNum: 1, pageSize: 5 }),
      getMessageBox({ category: 'notice', pageNum: 1, pageSize: 5 }),
      getMessageBox({ category: 'system', pageNum: 1, pageSize: 1 }),
      getMessageBox({ category: 'workflow', pageNum: 1, pageSize: 1 }),
    ]);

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
  unreadTotal.value = messageResults.reduce(
    (total, result) =>
      total +
      (result.status === 'fulfilled'
        ? Number(result.value.unreadCount ?? 0)
        : 0),
    0,
  );
  summaryError.value =
    tasks.status === 'rejected' ||
    messageResults.some((result) => result.status === 'rejected')
      ? '部分工作台摘要加载失败，请稍后刷新。'
      : '';
  loadingSummary.value = false;
}

function refreshAll() {
  void loadApps();
  void loadSummary();
  void loadStartable();
}

function openApp(app: BusinessApp) {
  if (!app.canEnter || !app.entry?.path) {
    return;
  }
  const resolved = router.resolve(app.entry.path);
  if (resolved.name === 'FallbackNotFound') {
    message.error('应用入口暂不可用，请联系管理员。');
    return;
  }
  void router.push(resolved.fullPath);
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
      message.error('业务页面暂不可用，请联系管理员。');
    }
    return;
  }
  void router
    .push(`/task/start?definitionId=${encodeURIComponent(definitionId)}`)
    .catch(() => {
      message.error('发起页面暂不可用，请联系管理员。');
    });
}

function openPendingTasks() {
  void router.push('/task/taskWaiting').catch(() => {
    message.error('待办页面暂不可用，请联系管理员。');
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
    title="工作台"
  >
    <template #extra>
      <Button
        :loading="loadingApps || loadingSummary || loadingStartable"
        @click="refreshAll"
      >
        刷新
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
          desc="需要处理的流程任务"
          icon="icon-[lucide--clipboard-check]"
          title="我的待办"
          :value="pendingTotal"
        >
          <template #action>
            <Button type="link" @click="openPendingTasks">查看待办</Button>
          </template>
        </StatCard>
        <StatCard
          class="dashboard-stat"
          color="warning"
          desc="站内信与业务通知"
          icon="icon-[lucide--bell]"
          title="未读消息"
          :value="unreadTotal"
        >
          <template #action>
            <Button type="link" @click="openMessages">消息中心</Button>
          </template>
        </StatCard>
        <StatCard
          class="dashboard-stat"
          color="success"
          desc="仅显示已发布且在可见范围内的应用"
          icon="icon-[lucide--layout-grid]"
          title="可见应用"
          :value="apps.length"
        />
      </section>

      <Card v-if="!startableFailed" title="常用流程">
        <template #extra>
          <a @click="router.push('/task/start')">全部流程</a>
        </template>
        <Spin :spinning="loadingStartable">
          <div
            v-if="!loadingStartable && startableDefinitions.length === 0"
            class="flex min-h-[120px] items-center justify-center"
          >
            <Empty
              description="暂无可发起的流程"
              :image="Empty.PRESENTED_IMAGE_SIMPLE"
            />
          </div>
          <div v-else class="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
            <button
              v-for="item in startableDefinitions"
              :key="String(item.definitionId)"
              type="button"
              class="quick-start-card"
              @click="openStart(item)"
            >
              <span class="block font-medium">{{ item.flowName }}</span>
              <span
                class="mt-1 block text-sm text-[var(--ant-color-text-secondary)]"
              >
                {{ item.formType === 0 ? '在线表单' : '业务表单' }}
              </span>
            </button>
          </div>
        </Spin>
      </Card>

      <section class="grid gap-4 xl:grid-cols-2">
        <Card class="h-full" title="最近待办">
          <template #extra>
            <a @click="openPendingTasks">全部待办</a>
          </template>
          <Spin :spinning="loadingSummary">
            <div
              v-if="!loadingSummary && pendingTasks.length === 0"
              class="flex min-h-[240px] items-center justify-center"
            >
              <Empty
                description="暂无待办任务"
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
                    {{ task.businessTitle || task.flowName || '待办任务' }}
                  </span>
                  <span
                    class="mt-1 block text-sm text-[var(--ant-color-text-secondary)]"
                  >
                    {{ task.nodeName || task.flowCode || '流程节点' }}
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

        <Card class="h-full" title="最新公告">
          <template #extra>
            <a @click="openMessages">全部消息</a>
          </template>
          <Spin :spinning="loadingSummary">
            <div
              v-if="!loadingSummary && latestNotices.length === 0"
              class="flex min-h-[240px] items-center justify-center"
            >
              <Empty
                description="暂无公告"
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
                    {{ notice.title || notice.message || '站内公告' }}
                  </span>
                  <span
                    class="mt-1 block text-sm text-[var(--ant-color-text-secondary)]"
                  >
                    {{ notice.content || '打开消息中心查看详情' }}
                  </span>
                </span>
                <Tag v-if="!notice.isRead" color="red">未读</Tag>
              </button>
            </div>
          </Spin>
        </Card>
      </section>

      <Card title="我的应用">
        <template #extra>
          <Button :loading="loadingApps" @click="loadApps">刷新应用</Button>
        </template>
        <Spin :spinning="loadingApps">
          <div
            v-if="!loadingApps && apps.length === 0"
            class="flex min-h-[160px] items-center justify-center"
          >
            <Empty
              description="暂无可见应用"
              :image="Empty.PRESENTED_IMAGE_SIMPLE"
            />
          </div>
          <div v-else class="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
            <AppCard
              v-for="app in apps"
              :key="app.id ?? app.code"
              :description="app.description || '暂无应用说明'"
              :disabled="!app.canEnter || !app.entry?.path"
              :title="app.name"
            >
              <template #action>
                <Button
                  type="primary"
                  :disabled="!app.canEnter || !app.entry?.path"
                  @click="openApp(app)"
                >
                  {{ app.canEnter ? '进入应用' : '暂无可用菜单' }}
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

.quick-start-card {
  padding: 16px;
  text-align: left;
  background: var(--ant-color-fill-quaternary);
  border: 1px solid var(--ant-color-border-secondary);
  border-radius: 8px;
}

.quick-start-card:hover {
  border-color: var(--ant-color-primary);
}
</style>
