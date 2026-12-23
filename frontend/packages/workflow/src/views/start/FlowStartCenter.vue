<!--
  共享发起流程中心（编排层）：加载 → 搜索/分类 → 卡片 → 抽屉。
  - 首屏不加载任何在线表单，也不请求分类树
  - 点击卡片：在线表单打开抽屉；业务表单命中路由才跳转，否则禁用
  - 成功态停在抽屉；共享包不出现任何业务端路由字面量（宿主 openTaskList 注入）
-->
<script setup lang="ts">
import type {
  StartableDefinition,
  WorkflowExecutionForm,
} from '@mud/workflow/core';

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

import { useWorkflowContext } from '../context.js';
import { resolveBusinessStartForm } from './business-start-forms.js';
import StartBusinessFormDrawer from './components/StartBusinessFormDrawer.vue';
import StartFlowGrid from './components/StartFlowGrid.vue';
import StartFlowToolbar from './components/StartFlowToolbar.vue';
import StartFormDrawer from './components/StartFormDrawer.vue';
import {
  buildCategoryTabs,
  buildStartSections,
  START_ALL_TAB,
} from './composables/use-start-catalog.js';
import { classifyStartFailure } from './composables/use-start-submit.js';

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

const drawerOpen = ref(false);
const selected = ref<null | StartableDefinition>(null);
const detail = ref<null | WorkflowExecutionForm>(null);
const detailLoading = ref(false);
const detailError = ref('');
let detailToken = 0;

const tabs = computed(() => buildCategoryTabs(items.value));
const sections = computed(() =>
  buildStartSections(items.value, keyword.value, activeTab.value, usage.value),
);

function isBusinessForm(item: StartableDefinition) {
  return item.formType === 1;
}

const selectedIsBusiness = computed(() =>
  selected.value ? isBusinessForm(selected.value) : false,
);

function disabledReasonOf(item: StartableDefinition) {
  if (!isBusinessForm(item)) return '';
  // 已登记的业务表单在抽屉内发起，无需可达业务路由
  if (resolveBusinessStartForm(item.formPath)) return '';
  const route0 = resolveBusinessFormRoute(router, {
    definitionId: String(item.definitionId),
    formPath: item.formPath ?? '',
    flowCode: item.flowCode,
  });
  return route0 ? '' : '该流程需在业务页面发起，当前地址不可用';
}

function syncQuery(definitionId?: string) {
  const query = { ...route.query };
  if (definitionId) {
    query.definitionId = definitionId;
  } else {
    delete query.definitionId;
  }
  if (JSON.stringify(query) === JSON.stringify(route.query)) return;
  void router.replace({ path: route.path, query });
}

async function loadDetail(item: StartableDefinition) {
  const token = ++detailToken;
  detailLoading.value = true;
  detailError.value = '';
  detail.value = null;
  try {
    const form = await context.api.start.loadOnlineForm(
      String(item.definitionId),
    );
    if (token !== detailToken) return;
    detail.value = form;
  } catch (error) {
    if (token !== detailToken) return;
    if (classifyStartFailure(error) === 'access') {
      closeDrawer();
      message.error('该流程的发起权限已变更，已从列表移除');
      await refreshList().catch(() => undefined);
      return;
    }
    detailError.value =
      error instanceof Error ? error.message : '在线表单加载失败';
  } finally {
    if (token === detailToken) detailLoading.value = false;
  }
}

async function refreshList() {
  items.value = await context.api.start.list();
}

async function openFlow(item: StartableDefinition) {
  // 已登记的业务表单统一在抽屉内发起；未登记的保留路由跳转兜底
  if (isBusinessForm(item) && !resolveBusinessStartForm(item.formPath)) {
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
  selected.value = item;
  drawerOpen.value = true;
  syncQuery(String(item.definitionId));
  if (!isBusinessForm(item)) await loadDetail(item);
}

function closeDrawer() {
  drawerOpen.value = false;
  detailToken += 1;
  selected.value = null;
  detail.value = null;
  detailError.value = '';
  syncQuery();
}

async function onAccessFailed(error: unknown) {
  closeDrawer();
  message.error('该流程的发起权限已变更，已从列表移除');
  try {
    await refreshList();
  } catch {
    // 全局 401 会清理会话，这里保留原错误提示即可
  }
  void error;
}

async function onRevisionConflict() {
  message.warning('流程已更新，请确认表单内容后重新提交');
  try {
    await refreshList();
    const current = selected.value;
    if (current) {
      const fresh = items.value.find(
        (item) => String(item.definitionId) === String(current.definitionId),
      );
      if (!fresh) {
        closeDrawer();
        message.error('该流程已下线');
        return;
      }
      selected.value = fresh;
      await loadDetail(fresh);
    }
  } catch {
    // 列表刷新失败时保留抽屉内输入
  }
}

async function restartDetail() {
  if (selected.value) await loadDetail(selected.value);
}

async function loadStats() {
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
  stats.value = settled
    .filter(
      (result): result is PromiseFulfilledResult<null | StartStatItem> =>
        result.status === 'fulfilled',
    )
    .map((result) => result.value)
    .filter((item): item is StartStatItem => Boolean(item));
}

async function load() {
  loading.value = true;
  loadError.value = '';
  try {
    await refreshList();
    usage.value = readWorkflowStartUsage(storageNamespace);
    void loadStats();
  } catch (error) {
    loadError.value =
      error instanceof Error ? error.message : '可发起流程加载失败';
  } finally {
    loading.value = false;
  }
  await openRequested();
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
  if (isBusinessForm(item) && !resolveBusinessStartForm(item.formPath)) {
    message.info('该流程使用业务表单，请从卡片点击进入');
    return;
  }
  selected.value = item;
  drawerOpen.value = true;
  if (!isBusinessForm(item)) await loadDetail(item);
}

watch(
  () => route.query.definitionId,
  (value) => {
    if (value === undefined) {
      if (drawerOpen.value) closeDrawer();
      return;
    }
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
          @update:keyword="keyword = $event"
        />
      </section>
      <section
        class="bg-card border-border flex min-h-0 flex-1 flex-col overflow-hidden rounded-lg border p-4"
      >
        <div class="min-h-0 flex-1 overflow-auto pr-1">
          <StartFlowGrid
            :active-id="selected ? String(selected.definitionId) : undefined"
            :disabled-reason-of="disabledReasonOf"
            :keyword="keyword"
            :sections="sections"
            @select="openFlow"
          />
        </div>
      </section>
    </div>

    <StartFormDrawer
      v-if="!selectedIsBusiness"
      :definition="selected"
      :error="detailError"
      :form="detail"
      :loading="detailLoading"
      :namespace="storageNamespace"
      :open="drawerOpen"
      @access-failed="onAccessFailed"
      @close="closeDrawer"
      @revision-conflict="onRevisionConflict"
      @restart="restartDetail"
      @started="usage = readWorkflowStartUsage(storageNamespace)"
    />
    <StartBusinessFormDrawer
      v-else
      :definition="selected"
      :open="drawerOpen"
      @close="closeDrawer"
      @started="usage = readWorkflowStartUsage(storageNamespace)"
    />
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
