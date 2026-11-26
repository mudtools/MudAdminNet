<script setup lang="ts">
import type { MobileTaskSummary, TaskKind } from '@/types/mobile';

import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { useRoute } from 'vue-router';

import {
  Empty,
  List,
  PullRefresh,
  Sticky,
  Tab,
  Tabs,
  Tag,
} from '@/adapters/mobile-ui';
import ErrorState from '@/components/ErrorState.vue';
import PageHeader from '@/components/PageHeader.vue';
import { errorMessage } from '@/utils/errors';
import { formatDateTime } from '@/utils/format';
import { useAppEventBus, useNetwork, useProjection } from '@/utils/inject';

const route = useRoute();
const projection = useProjection();
const network = useNetwork();
const events = useAppEventBus();
const kind = computed<TaskKind>(() => {
  const value = String(route.params.kind);
  return value === 'copy' || value === 'done' ? value : 'wait';
});
const tabs = [
  { name: 'wait', title: '待办' },
  { name: 'copy', title: '抄送' },
  { name: 'done', title: '已办' },
];
const items = ref<MobileTaskSummary[]>([]);
const loading = ref(false);
const refreshing = ref(false);
const finished = ref(false);
const loadError = ref('');
const pageNum = ref(1);
const pageSize = 15;
let requestSequence = 0;

async function load(reset = false) {
  if (loading.value && !reset) return;
  if (reset) {
    requestSequence += 1;
    pageNum.value = 1;
    finished.value = false;
    items.value = [];
  }
  if (!network.online) {
    loadError.value = '网络已断开，请恢复连接后重试。';
    loading.value = false;
    refreshing.value = false;
    return;
  }
  if (finished.value) {
    refreshing.value = false;
    return;
  }
  const sequence = ++requestSequence;
  const requestedKind = kind.value;
  const requestedPage = pageNum.value;
  loading.value = true;
  loadError.value = '';
  try {
    const page = await projection.list(requestedKind, {
      pageNum: requestedPage,
      pageSize,
    });
    if (sequence !== requestSequence || requestedKind !== kind.value) return;
    items.value.push(...page.items);
    pageNum.value = requestedPage + 1;
    finished.value = items.value.length >= page.total;
  } catch (reason) {
    if (sequence !== requestSequence) return;
    loadError.value = errorMessage(reason);
    finished.value = false;
  } finally {
    if (sequence === requestSequence) {
      loading.value = false;
      refreshing.value = false;
    }
  }
}

const removeResume = events.on('app:resume', () => void load(true));
const removeNetwork = events.on('network:change', (online) => {
  if (online && loadError.value) void load(true);
});
watch(kind, () => void load(true), { immediate: true });
onBeforeUnmount(() => {
  requestSequence += 1;
  removeResume();
  removeNetwork();
});
</script>

<template>
  <div class="task-list-page">
    <PageHeader :title="tabs.find((item) => item.name === kind)?.title" />
    <Sticky>
      <Tabs
        :active="kind"
        @change="
          (value) => $router.replace({ name: 'tasks', params: { kind: value } })
        "
      >
        <Tab
          v-for="tab in tabs"
          :key="tab.name"
          :name="tab.name"
          :title="tab.title"
        />
      </Tabs>
    </Sticky>

    <PullRefresh v-model="refreshing" @refresh="load(true)">
      <List
        v-model:loading="loading"
        :error="!!loadError"
        :finished="finished"
        :immediate-check="false"
        @load="load()"
      >
        <RouterLink
          v-for="item in items"
          :key="`${kind}-${item.id}`"
          class="task-card"
          :to="{ name: 'task-detail', params: { kind, taskId: item.id } }"
        >
          <div class="task-title">
            <h3>{{ item.title }}</h3>
            <Tag v-if="kind === 'copy' && item.unread" type="danger">未读</Tag>
          </div>
          <p class="flow-name">{{ item.flowName }} · {{ item.nodeName }}</p>
          <dl>
            <div>
              <dt>发起人</dt>
              <dd>{{ item.createByName || '-' }}</dd>
            </div>
            <div>
              <dt>发起时间</dt>
              <dd>{{ formatDateTime(item.createTime) }}</dd>
            </div>
          </dl>
        </RouterLink>

        <Empty
          v-if="!loading && !loadError && items.length === 0"
          description="暂无任务"
        />
        <ErrorState
          v-if="loadError"
          :message="loadError"
          :offline="!network.online"
          @retry="load(true)"
        />
        <div v-else-if="finished && items.length" class="list-end">
          没有更多了
        </div>
      </List>
    </PullRefresh>
  </div>
</template>

<style scoped>
.task-list-page {
  min-height: 100vh;
}

.task-card {
  display: block;
  padding: 15px;
  margin: 10px 12px;
  color: inherit;
  text-decoration: none;
  background: #fff;
  border-radius: 10px;
}

.task-title {
  display: flex;
  gap: 10px;
  align-items: flex-start;
  justify-content: space-between;
}

.task-title h3 {
  flex: 1;
  margin: 0;
  font-size: 16px;
  line-height: 1.45;
}

.flow-name {
  margin: 8px 0 12px;
  font-size: 12px;
  color: var(--van-primary-color);
}

dl {
  display: grid;
  gap: 5px;
  margin: 0;
}

dl div {
  display: flex;
  font-size: 12px;
  line-height: 1.5;
}

dt {
  flex: 0 0 64px;
  color: var(--van-text-color-3);
}

dd {
  margin: 0;
  color: var(--van-text-color-2);
}

.list-end {
  padding: 18px;
  font-size: 12px;
  color: var(--van-text-color-3);
  text-align: center;
}
</style>
