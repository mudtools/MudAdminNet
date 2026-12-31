<!--
  共享发起流程中心（编排层）：加载 → 搜索/分类 → 卡片，点击卡片跳转独立整页表单。
  - 首屏不加载任何表单，也不请求分类树
  - 在线表单跳转宿主注入的独立发起页；业务表单命中路由才跳转，否则禁用
  - 共享包不出现任何业务端路由字面量（宿主 openOnlineStart / openBusinessForm 注入）
-->
<script setup lang="ts">
import type { StartableDefinition } from '@mud/workflow/core';

import type { WorkflowTaskListKind } from '../api.js';

import { computed, onMounted, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { Page } from '@mud/ui/business';
import {
  openBusinessForm,
  readWorkflowStartUsage,
  resolveBusinessFormRoute,
} from '@mud/workflow/core';
import { Alert, Button, Empty, message, Skeleton } from 'antdv-next';

import { useAsyncGuard } from '../composables/async-guard.js';
import { useWorkflowContext } from '../context.js';
import StartFlowGrid from './components/StartFlowGrid.vue';
import StartFlowToolbar from './components/StartFlowToolbar.vue';
import {
  buildCategoryTabs,
  buildStartSections,
  START_ALL_TAB,
} from './composables/use-start-catalog.js';

interface StartStatItem {
  count: number;
  kind: WorkflowTaskListKind;
  label: string;
}

const context = useWorkflowContext();
const storageNamespace = context.namespace?.trim() || 'workflow';
const route = useRoute();
const router = useRouter();

const loading = ref(false);
const loadError = ref('');
const items = ref<StartableDefinition[]>([]);
const keyword = ref('');
const activeTab = ref(START_ALL_TAB);
const usage = ref(readWorkflowStartUsage(storageNamespace));
const stats = ref<StartStatItem[]>([]);
const listGuard = useAsyncGuard();
const statsGuard = useAsyncGuard();

const STAT_ICONS: Record<WorkflowTaskListKind, string> = {
  waiting: 'icon-[lucide--inbox]',
  finished: 'icon-[lucide--circle-check]',
  copy: 'icon-[lucide--send]',
  started: 'icon-[lucide--file-text]',
};

function statIcon(kind: WorkflowTaskListKind) {
  return STAT_ICONS[kind] ?? 'icon-[lucide--dot]';
}

function onStatClick(kind: WorkflowTaskListKind) {
  context.openTaskList?.(kind);
}

const tabs = computed(() => buildCategoryTabs(items.value));
const sections = computed(() =>
  buildStartSections(items.value, keyword.value, activeTab.value, usage.value),
);

function isBusinessForm(item: StartableDefinition) {
  return item.formType === 1;
}

function disabledReasonOf(item: StartableDefinition) {
  if (!isBusinessForm(item)) return '';
  const route0 = resolveBusinessFormRoute(router, {
    definitionId: String(item.definitionId),
    formPath: item.formPath ?? '',
    flowCode: item.flowCode,
  });
  return route0 ? '' : '该流程需在业务页面发起，当前地址不可用';
}

/** 点击卡片：在线表单跳独立发起页；业务表单跳其业务发起页。 */
async function openFlow(item: StartableDefinition) {
  if (isBusinessForm(item)) {
    if (disabledReasonOf(item)) {
      message.warning('该流程需在业务页面发起，当前地址不可用');
      return;
    }
    const opened = await openBusinessForm(router, {
      definitionId: String(item.definitionId),
      formPath: item.formPath ?? '',
      flowCode: item.flowCode,
      from: 'start-center',
    });
    if (!opened) message.error('业务表单地址无效或不可访问，请联系管理员');
    return;
  }
  if (!context.openOnlineStart) {
    message.error('当前环境不支持在线表单发起，请联系管理员');
    return;
  }
  context.openOnlineStart(String(item.definitionId));
}

async function loadStats() {
  const token = statsGuard.next();
  const canTask = context.hasAccess(['workflow:task:list']);
  const canInstance = context.hasAccess(['workflow:instance:currentList']);
  const requests: Promise<null | StartStatItem>[] = [];
  const count = async (
    kind: WorkflowTaskListKind,
    label: string,
    request: () => Promise<{ total: number }>,
  ): Promise<null | StartStatItem> => {
    try {
      return { kind, label, count: (await request()).total ?? 0 };
    } catch {
      return null;
    }
  };
  if (canTask) {
    requests.push(
      count('waiting', '待处理', () =>
        context.api.task.pageWaiting({ pageNum: 1, pageSize: 1 }),
      ),
      count('finished', '已处理', () =>
        context.api.task.pageFinished({ pageNum: 1, pageSize: 1 }),
      ),
      count('copy', '抄送我的', () =>
        context.api.task.pageCopies({ pageNum: 1, pageSize: 1 }),
      ),
    );
  }
  if (canInstance) {
    requests.push(
      count('started', '我发起的', () =>
        context.api.task.pageInstances({ pageNum: 1, pageSize: 1 }),
      ),
    );
  }
  const settled = await Promise.allSettled(requests);
  if (!statsGuard.isCurrent(token)) return;
  stats.value = settled
    .filter(
      (result): result is PromiseFulfilledResult<null | StartStatItem> =>
        result.status === 'fulfilled',
    )
    .map((result) => result.value)
    .filter((item): item is StartStatItem => Boolean(item));
}

async function load() {
  const token = listGuard.next();
  loading.value = true;
  loadError.value = '';
  try {
    const list = await context.api.start.list();
    if (!listGuard.isCurrent(token)) return;
    items.value = list;
    usage.value = readWorkflowStartUsage(storageNamespace);
    void loadStats();
  } catch (error) {
    if (!listGuard.isCurrent(token)) return;
    loadError.value =
      error instanceof Error ? error.message : '可发起流程加载失败';
  } finally {
    if (listGuard.isCurrent(token)) loading.value = false;
  }
  if (listGuard.isCurrent(token)) await openRequested();
}

function requestedDefinitionId() {
  const value = route.query.definitionId;
  return typeof value === 'string' ? value.trim() : '';
}

async function openRequested() {
  const definitionId = requestedDefinitionId();
  if (!definitionId || loadError.value) return;
  const item = items.value.find(
    (candidate) => String(candidate.definitionId) === definitionId,
  );
  if (!item) {
    message.warning('未找到指定的可发起流程，请检查链接或刷新列表');
    return;
  }
  await openFlow(item);
}

watch(
  () => route.query.definitionId,
  (value) => {
    if (value === undefined) return;
    if (!loading.value) void openRequested();
  },
);

onMounted(() => {
  void load();
});
</script>

<template>
  <Page
    auto-content-height
    content-class="flex min-h-0 flex-col gap-3"
    description="从可发起的流程中选择并提交申请，可按分类筛选或用关键词搜索。"
    icon="icon-[lucide--rocket]"
    title="发起流程"
  >
    <template #extra>
      <div
        v-if="stats.length > 0"
        class="flex flex-wrap items-center justify-end gap-2"
      >
        <button
          v-for="stat in stats"
          :key="stat.kind"
          type="button"
          class="start-stat-chip"
          :class="{
            clickable: Boolean(context.openTaskList) && stat.count > 0,
          }"
          @click="onStatClick(stat.kind)"
        >
          <span
            aria-hidden="true"
            class="start-stat-chip__icon"
            :class="statIcon(stat.kind)"
          ></span>
          <span>{{ stat.label }}</span>
          <span class="start-stat-chip__count">{{ stat.count }}</span>
        </button>
      </div>
    </template>

    <Alert
      v-if="loadError"
      :message="loadError"
      show-icon
      type="error"
      class="mb-3 shrink-0"
    >
      <template #action>
        <Button size="small" @click="load">重试</Button>
      </template>
    </Alert>

    <Skeleton v-if="loading" active :paragraph="{ rows: 6 }" />
    <Empty
      v-else-if="!loadError && items.length === 0"
      description="暂无可发起的流程，请联系管理员配置流程和发起范围"
    />
    <div v-else-if="!loadError" class="flex min-h-0 flex-1 flex-col gap-3">
      <section class="bg-card border-border shrink-0 rounded-lg border p-4">
        <StartFlowToolbar
          v-model:keyword="keyword"
          :active-tab="activeTab"
          :tabs="tabs"
          @select-tab="activeTab = $event"
        />
      </section>
      <section
        class="bg-card border-border flex min-h-0 flex-1 flex-col overflow-hidden rounded-lg border p-4"
      >
        <div class="min-h-0 flex-1 overflow-auto pr-1">
          <StartFlowGrid
            :disabled-reason-of="disabledReasonOf"
            :keyword="keyword"
            :sections="sections"
            @select="openFlow"
          />
        </div>
      </section>
    </div>
  </Page>
</template>

<style scoped>
.start-stat-chip {
  display: inline-flex;
  gap: 6px;
  align-items: center;
  padding: 4px 10px;
  font-size: 13px;
  color: var(--ant-color-text-secondary, #6b7280);
  cursor: default;
  background: var(--ant-color-fill-tertiary, #f3f4f6);
  border: 1px solid transparent;
  border-radius: 999px;
}

.start-stat-chip.clickable {
  cursor: pointer;
}

.start-stat-chip.clickable:hover {
  color: var(--ant-color-primary, #1677ff);
  background: var(--ant-color-primary-bg, #e6f4ff);
  border-color: var(--ant-color-primary-border, #91caff);
}

.start-stat-chip__icon {
  width: 14px;
  height: 14px;
  color: var(--ant-color-primary, #1677ff);
}

.start-stat-chip__count {
  font-weight: 600;
  color: var(--ant-color-text, #1f2329);
}
</style>
