<script setup lang="ts">
import type { WorkspaceEntry } from '@/workspace/entries';

import { computed, onMounted, onUnmounted, ref } from 'vue';

import { Cell, CellGroup, Icon, Tag } from '@/adapters/mobile-ui';
import ErrorState from '@/components/ErrorState.vue';
import PageHeader from '@/components/PageHeader.vue';
import { useAppName } from '@/composables/use-app-name';
import { APP_CLIENT_ID } from '@/config';
import { errorMessage } from '@/utils/errors';
import {
  useAppEventBus,
  useMobileApi,
  useNetwork,
  useSession,
} from '@/utils/inject';
import { mapWorkspaceEntries } from '@/workspace/entries';

const session = useSession();
const api = useMobileApi();
const network = useNetwork();
const events = useAppEventBus();
const appName = useAppName();
const loading = ref(false);
const loaded = ref(false);
const loadError = ref('');
const entryError = ref('');
const unread = ref(0);
const pendingCount = ref<null | number>(null);
const entries = ref<WorkspaceEntry[]>([]);
const greeting = computed(() => {
  const hour = new Date().getHours();
  return hour < 6
    ? '夜深了'
    : hour < 12
      ? '早上好'
      : hour < 18
        ? '下午好'
        : '晚上好';
});

/** 平台级入口始终可用；业务入口由角色授权 + 菜单 mobile 标记驱动 */
const platformShortcuts: WorkspaceEntry[] = [
  {
    color: '#ff976a',
    icon: 'envelop-o',
    title: '消息中心',
    to: { name: 'messages' },
  },
  {
    color: '#07c160',
    icon: 'phone-o',
    title: '登录设备',
    to: { name: 'devices' },
  },
];

const shortcuts = computed<WorkspaceEntry[]>(() => [
  ...entries.value,
  ...platformShortcuts,
]);

async function load() {
  if (loading.value || !network.online) return;
  loading.value = true;
  loadError.value = '';
  entryError.value = '';
  try {
    const [messages, tasks, routers] = await Promise.allSettled([
      api.unreadMessages(),
      api.tasks('wait', { pageNum: 1, pageSize: 1 }),
      api.routers(),
    ]);
    if (messages.status === 'fulfilled') unread.value = messages.value;
    if (tasks.status === 'fulfilled') pendingCount.value = tasks.value.total;
    if (routers.status === 'fulfilled') {
      entries.value = mapWorkspaceEntries(routers.value, (message) =>
        console.warn(message),
      );
    } else {
      entryError.value = '入口加载失败，请重试';
    }
    if (messages.status === 'rejected' && tasks.status === 'rejected') {
      loadError.value = errorMessage(messages.reason);
    }
    loaded.value = true;
  } finally {
    loading.value = false;
  }
}

const removeResume = events.on('app:resume', () => void load());
const removeNetwork = events.on('network:change', (online) => {
  if (online) void load();
});
onMounted(() => void load());
onUnmounted(() => {
  removeResume();
  removeNetwork();
});
</script>

<template>
  <div class="home-page">
    <PageHeader :title="appName" />
    <header class="hero">
      <div>
        <p>
          {{ greeting }}，{{
            session.userInfo?.realName || session.userInfo?.username
          }}
        </p>
        <h2>移动审批工作台</h2>
      </div>
      <Icon name="user-circle-o" size="42" />
    </header>

    <section class="summary-card">
      <RouterLink :to="{ name: 'tasks', params: { kind: 'wait' } }">
        <span>我的待办</span>
        <strong>{{ pendingCount ?? (loading ? '…' : '-') }}</strong>
      </RouterLink>
      <RouterLink :to="{ name: 'messages' }">
        <span>未读消息</span>
        <strong>{{ unread }}</strong>
        <Tag v-if="unread > 0" type="danger">{{
          unread > 99 ? '99+' : unread
        }}</Tag>
      </RouterLink>
    </section>

    <section class="shortcut-grid">
      <RouterLink
        v-for="item in shortcuts"
        :key="`${item.title}:${String(item.to)}`"
        :to="item.to"
      >
        <Icon :color="item.color" :name="item.icon" size="25" />
        <span>{{ item.title }}</span>
      </RouterLink>
    </section>

    <p v-if="entryError" class="inline-error" role="status">
      {{ entryError }}
      <button class="entry-retry" type="button" @click="load">重试</button>
    </p>

    <section class="panel">
      <h3>应用信息</h3>
      <CellGroup inset>
        <Cell title="客户端" :value="APP_CLIENT_ID" />
        <Cell
          title="会话命名空间"
          :value="network.source === 'native' ? 'APP 独立存储' : 'H5 独立存储'"
        />
        <Cell
          title="消息通道"
          :value="
            network.source === 'native'
              ? '原生推送 + 消息中心'
              : '消息中心（H5）'
          "
        />
      </CellGroup>
    </section>

    <ErrorState
      v-if="loadError && !loaded"
      :message="loadError"
      @retry="load"
    />
    <p v-else-if="loadError" class="inline-error" role="status">
      {{ loadError }}，可进入对应页面重试。
    </p>
  </div>
</template>

<style scoped>
.home-page {
  min-height: 100vh;
}

.hero {
  box-sizing: border-box;
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 26px 20px 32px;
  color: #fff;
  background: linear-gradient(
    135deg,
    var(--mud-color-primary),
    var(--mud-color-primary-gradient-end)
  );
}

.hero p {
  margin: 0 0 6px;
  font-size: 14px;
  opacity: 0.9;
}

.hero h2 {
  margin: 0;
  font-size: 22px;
}

.summary-card {
  position: relative;
  display: grid;
  grid-template-columns: 1fr 1fr;
  margin: -16px 14px 14px;
  background: #fff;
  border-radius: 12px;
  box-shadow: 0 6px 18px rgb(31 45 61 / 6%);
}

.summary-card a {
  position: relative;
  padding: 18px 20px;
  color: inherit;
  text-decoration: none;
}

.summary-card a + a {
  border-left: 1px solid #f0f0f0;
}

.summary-card span {
  display: block;
  font-size: 12px;
  color: var(--van-text-color-2);
}

.summary-card strong {
  display: block;
  margin-top: 4px;
  font-size: 26px;
}

.summary-card :deep(.van-tag) {
  position: absolute;
  top: 32px;
  right: 14px;
}

.shortcut-grid {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  padding: 20px 10px;
  background: #fff;
}

.shortcut-grid a {
  display: flex;
  flex-direction: column;
  gap: 9px;
  align-items: center;
  font-size: 12px;
  color: var(--van-text-color);
  text-decoration: none;
}

.panel {
  padding-bottom: 16px;
  margin-top: 12px;
}

.panel h3 {
  margin: 18px 16px 10px;
  font-size: 15px;
}

.inline-error {
  padding: 0 16px;
  font-size: 12px;
  color: var(--van-danger-color);
}

.entry-retry {
  padding: 0;
  margin-left: 6px;
  font-size: 12px;
  color: var(--van-primary-color);
  text-decoration: underline;
  cursor: pointer;
  background: none;
  border: none;
}
</style>
