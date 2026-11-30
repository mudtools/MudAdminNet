<script setup lang="ts">
import type { MessageCategory, MobileMessage } from '@/types/mobile';

import { onBeforeUnmount, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import {
  Empty,
  Icon,
  List,
  PullRefresh,
  showToast,
  Sticky,
  Tab,
  Tabs,
  Tag,
} from '@/adapters/mobile-ui';
import ErrorState from '@/components/ErrorState.vue';
import PageHeader from '@/components/PageHeader.vue';
import { mobileDeepLink } from '@/native/deep-link';
import { errorMessage } from '@/utils/errors';
import { formatDateTime } from '@/utils/format';
import { useAppEventBus, useMobileApi, useNetwork } from '@/utils/inject';

const router = useRouter();
const api = useMobileApi();
const network = useNetwork();
const events = useAppEventBus();
const categories: { name: MessageCategory; title: string }[] = [
  { name: 'notice', title: '通知' },
  { name: 'system', title: '系统' },
  { name: 'workflow', title: '流程' },
];
const category = ref<MessageCategory>('notice');
const items = ref<MobileMessage[]>([]);
const unreadCount = ref(0);
const pageNum = ref(1);
const pageSize = 20;
const loading = ref(false);
const refreshing = ref(false);
const finished = ref(false);
const loadError = ref('');
let sequence = 0;

async function load(reset = false) {
  if (loading.value && !reset) return;
  if (reset) {
    sequence += 1;
    pageNum.value = 1;
    finished.value = false;
    items.value = [];
    unreadCount.value = 0;
  }
  if (!network.online) {
    loadError.value = '网络已断开，无法加载消息。';
    loading.value = false;
    refreshing.value = false;
    return;
  }
  if (finished.value) {
    refreshing.value = false;
    return;
  }
  const current = ++sequence;
  const requestedCategory = category.value;
  const requestedPage = pageNum.value;
  loading.value = true;
  loadError.value = '';
  try {
    const page = await api.messages({
      category: requestedCategory,
      pageNum: requestedPage,
      pageSize,
    });
    if (current !== sequence || requestedCategory !== category.value) return;
    items.value.push(...page.items);
    unreadCount.value = page.unreadCount;
    pageNum.value = requestedPage + 1;
    finished.value = !page.hasMore;
  } catch (reason) {
    if (current === sequence) loadError.value = errorMessage(reason);
  } finally {
    if (current === sequence) {
      loading.value = false;
      refreshing.value = false;
    }
  }
}

async function open(message: MobileMessage) {
  if (!message.isRead) {
    try {
      // false 表示该消息此前已被标记；两种返回都按服务端已读状态处理。
      await api.markMessageRead(message.messageId);
      message.isRead = true;
      try {
        const page = await api.messages({
          category: message.category,
          pageNum: 1,
          pageSize: 20,
        });
        const latest = page.items.find(
          (item) => item.messageId === message.messageId,
        );
        message.isRead = latest?.isRead ?? true;
        unreadCount.value = page.unreadCount;
      } catch {
        showToast('已读状态已更新，未读数刷新失败，请下拉重试。');
      }
    } catch {
      showToast('标记已读失败，请稍后重试');
    }
  }
  const link = mobileDeepLink(message.path);
  if (link) {
    void router.push(link);
    return;
  }
  // 后端站内信落的是 PC 菜单路径，APP 未登记映射时不静默失败，给出可解释提示
  if (message.path) showToast('该消息在当前端不可打开');
}

const removeChanged = events.on('messages:changed', () => void load(true));
const removeNetwork = events.on('network:change', (online) => {
  if (online && loadError.value) void load(true);
});
watch(category, () => void load(true), { immediate: true });
onBeforeUnmount(() => {
  sequence += 1;
  removeChanged();
  removeNetwork();
});
</script>

<template>
  <div class="messages-page">
    <PageHeader title="消息中心" />
    <div class="channel-note">
      <Icon name="bullhorn-o" />
      <span>H5 使用消息中心接收通知；APP 同时接收原生推送。</span>
    </div>
    <Sticky>
      <Tabs v-model:active="category">
        <Tab
          v-for="item in categories"
          :key="item.name"
          :name="item.name"
          :title="item.title"
        />
      </Tabs>
    </Sticky>
    <PullRefresh v-model="refreshing" @refresh="load(true)">
      <List
        v-model:loading="loading"
        :finished="finished"
        :error="!!loadError"
        :immediate-check="false"
        @load="load()"
      >
        <button
          v-for="message in items"
          :key="message.messageId"
          class="message-card"
          :class="{ unread: !message.isRead }"
          type="button"
          @click="open(message)"
        >
          <span class="message-icon"
            ><Icon
              :name="message.isRead ? 'envelop-o' : 'comment-circle-o'"
              size="22"
          /></span>
          <span class="message-body">
            <span class="message-title"
              ><strong>{{ message.title }}</strong
              ><time>{{ formatDateTime(message.createTime) }}</time></span
            >
            <span class="message-content">{{ message.content }}</span>
            <Tag plain type="primary">{{
              categories.find((item) => item.name === message.category)?.title
            }}</Tag>
          </span>
          <i v-if="!message.isRead" class="unread-dot" aria-label="未读" />
        </button>
        <Empty
          v-if="!loading && !loadError && !items.length"
          description="暂无消息"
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
    <p class="unread-total">当前分类未读 {{ unreadCount }} 条</p>
  </div>
</template>

<style scoped>
.messages-page {
  min-height: 100vh;
}

.channel-note {
  display: flex;
  gap: 7px;
  align-items: center;
  padding: 10px 14px;
  font-size: 12px;
  line-height: 1.5;
  color: #47648a;
  background: #edf5ff;
}

.message-card {
  position: relative;
  box-sizing: border-box;
  display: flex;
  gap: 10px;
  width: 100%;
  padding: 14px;
  color: inherit;
  text-align: left;
  background: #fff;
  border: 0;
  border-bottom: 1px solid #f2f2f2;
}

.message-icon {
  display: flex;
  flex: 0 0 38px;
  align-items: center;
  justify-content: center;
  height: 38px;
  color: var(--van-primary-color);
  background: #edf5ff;
  border-radius: 50%;
}

.message-body {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 7px;
  min-width: 0;
}

.message-title {
  display: flex;
  gap: 8px;
  align-items: center;
  justify-content: space-between;
}

.message-title strong {
  flex: 1;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 14px;
  white-space: nowrap;
}

.message-title time {
  flex: 0 0 auto;
  font-size: 12px;
  color: var(--van-text-color-3);
}

.message-content {
  display: -webkit-box;
  overflow: hidden;
  -webkit-line-clamp: 2;
  font-size: 12px;
  line-height: 1.6;
  color: var(--van-text-color-2);
  -webkit-box-orient: vertical;
}

.message-body :deep(.van-tag) {
  align-self: flex-start;
}

.unread-dot {
  position: absolute;
  top: 20px;
  right: 8px;
  width: 7px;
  height: 7px;
  background: var(--van-danger-color);
  border-radius: 50%;
}

.unread .message-title strong {
  font-weight: 600;
}

.list-end {
  padding: 16px;
  font-size: 12px;
  color: var(--van-text-color-3);
  text-align: center;
}

.unread-total {
  padding: 0 14px 12px;
  margin: 0;
  font-size: 11px;
  color: var(--van-text-color-3);
  text-align: right;
}
</style>
