<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue';

import { Cell, CellGroup, Icon, Tag } from '@/adapters/mobile-ui';
import { ErrorState } from '@/components/ErrorState';
import { PageHeader } from '@/components/PageHeader';
import { errorMessage } from '@/utils/errors';
import {
  useAppEventBus,
  useMobileApi,
  useNetwork,
  useSession,
} from '@/utils/inject';

const session = useSession();
const api = useMobileApi();
const network = useNetwork();
const events = useAppEventBus();
const loading = ref(false);
const loaded = ref(false);
const loadError = ref('');
const unread = ref(0);
const pendingCount = ref<null | number>(null);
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

const shortcuts = [
  {
    color: '#1677ff',
    icon: 'todo-list-o',
    title: '待办任务',
    to: { name: 'tasks', params: { kind: 'wait' } },
  },
  {
    color: '#ff976a',
    icon: 'envelop-o',
    title: '消息中心',
    to: { name: 'messages' },
  },
  {
    color: '#7235dd',
    icon: 'description-o',
    title: '已办任务',
    to: { name: 'tasks', params: { kind: 'done' } },
  },
  {
    color: '#07c160',
    icon: 'phone-o',
    title: '登录设备',
    to: { name: 'devices' },
  },
];

async function load() {
  if (loading.value || !network.online) return;
  loading.value = true;
  loadError.value = '';
  try {
    const [messages, tasks] = await Promise.allSettled([
      api.unreadMessages(),
      api.tasks('wait', { pageNum: 1, pageSize: 1 }),
    ]);
    if (messages.status === 'fulfilled') unread.value = messages.value;
    if (tasks.status === 'fulfilled') pendingCount.value = tasks.value.total;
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
    <PageHeader title="MudAdmin" />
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
      <RouterLink v-for="item in shortcuts" :key="item.title" :to="item.to">
        <Icon :color="item.color" :name="item.icon" size="25" />
        <span>{{ item.title }}</span>
      </RouterLink>
    </section>

    <section class="panel">
      <h3>应用信息</h3>
      <CellGroup inset>
        <Cell title="客户端" value="mud-app-2026" />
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
  align-items: center;
  background: linear-gradient(135deg, #1677ff, #4c8dff);
  box-sizing: border-box;
  color: #fff;
  display: flex;
  justify-content: space-between;
  padding: 26px 20px 32px;
}
.hero p {
  font-size: 14px;
  margin: 0 0 6px;
  opacity: 0.9;
}
.hero h2 {
  font-size: 22px;
  margin: 0;
}
.summary-card {
  background: #fff;
  border-radius: 12px;
  box-shadow: 0 6px 18px rgb(31 45 61 / 6%);
  display: grid;
  grid-template-columns: 1fr 1fr;
  margin: -16px 14px 14px;
  position: relative;
}
.summary-card a {
  color: inherit;
  padding: 18px 20px;
  position: relative;
  text-decoration: none;
}
.summary-card a + a {
  border-left: 1px solid #f0f0f0;
}
.summary-card span {
  color: var(--van-text-color-2);
  display: block;
  font-size: 12px;
}
.summary-card strong {
  display: block;
  font-size: 26px;
  margin-top: 4px;
}
.summary-card :deep(.van-tag) {
  position: absolute;
  right: 14px;
  top: 32px;
}
.shortcut-grid {
  background: #fff;
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  padding: 20px 10px;
}
.shortcut-grid a {
  align-items: center;
  color: var(--van-text-color);
  display: flex;
  flex-direction: column;
  font-size: 12px;
  gap: 9px;
  text-decoration: none;
}
.panel {
  margin-top: 12px;
  padding-bottom: 16px;
}
.panel h3 {
  font-size: 15px;
  margin: 18px 16px 10px;
}
.inline-error {
  color: var(--van-danger-color);
  font-size: 12px;
  padding: 0 16px;
}
</style>
