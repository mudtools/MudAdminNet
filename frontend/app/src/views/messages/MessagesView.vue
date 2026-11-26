<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import {
  Empty,
  Icon,
  List,
  PullRefresh,
  Tag,
  Toast,
} from '@/adapters/mobile-ui';
import { ErrorState } from '@/components/ErrorState';
import { PageHeader } from '@/components/PageHeader';
import type { MobileMessage } from '@/types/mobile';
import { formatDateTime } from '@/utils/format';
import { errorMessage } from '@/utils/errors';
import { useAppEventBus, useMobileApi, useNetwork } from '@/utils/inject';
import { mobileDeepLink } from '@/native/deep-link';

const router = useRouter();
const api = useMobileApi();
const network = useNetwork();
const events = useAppEventBus();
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
  if (loading.value) return;
  if (!network.online) {
    loadError.value = '网络已断开，无法加载消息。';
    loading.value = false;
    refreshing.value = false;
    return;
  }
  if (reset) {
    pageNum.value = 1;
    finished.value = false;
    items.value = [];
  }
  if (finished.value) {
    refreshing.value = false;
    return;
  }
  const current = ++sequence;
  loading.value = true;
  loadError.value = '';
  try {
    const page = await api.messages({
      pageNum: pageNum.value,
      pageSize,
    });
    if (current !== sequence) return;
    items.value.push(...page.rows);
    unreadCount.value = page.unreadCount;
    pageNum.value += 1;
    finished.value = items.value.length >= page.total;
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
      await api.markMessageRead(message.id);
      message.isRead = true;
      unreadCount.value = Math.max(0, unreadCount.value - 1);
    } catch {
      Toast('标记已读失败，请稍后重试');
    }
  }
  const link = mobileDeepLink(message.link);
  if (link) void router.push(link);
}

const removeChanged = events.on('messages:changed', () => void load(true));
const removeNetwork = events.on('network:change', (online) => {
  if (online && loadError.value) void load(true);
});
watch(
  () => network.online,
  (online) => {
    if (online && !items.value.length && !finished.value) void load(true);
  },
  { immediate: true },
);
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
          :key="message.id"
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
            <Tag plain type="primary">{{ message.type }}</Tag>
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
    <p class="unread-total">未读 {{ unreadCount }} 条</p>
  </div>
</template>

<style scoped>
.messages-page {
  min-height: 100vh;
}
.channel-note {
  align-items: center;
  background: #edf5ff;
  color: #47648a;
  display: flex;
  font-size: 12px;
  gap: 7px;
  line-height: 1.5;
  padding: 10px 14px;
}
.message-card {
  background: #fff;
  border: 0;
  border-bottom: 1px solid #f2f2f2;
  box-sizing: border-box;
  color: inherit;
  display: flex;
  gap: 10px;
  padding: 14px;
  position: relative;
  text-align: left;
  width: 100%;
}
.message-icon {
  align-items: center;
  background: #edf5ff;
  border-radius: 50%;
  color: var(--van-primary-color);
  display: flex;
  flex: 0 0 38px;
  height: 38px;
  justify-content: center;
}
.message-body {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 7px;
  min-width: 0;
}
.message-title {
  align-items: center;
  display: flex;
  gap: 8px;
  justify-content: space-between;
}
.message-title strong {
  flex: 1;
  font-size: 14px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.message-title time {
  color: var(--van-text-color-3);
  flex: 0 0 auto;
  font-size: 10px;
}
.message-content {
  color: var(--van-text-color-2);
  display: -webkit-box;
  font-size: 12px;
  line-height: 1.6;
  overflow: hidden;
  -webkit-box-orient: vertical;
  -webkit-line-clamp: 2;
}
.message-body :deep(.van-tag) {
  align-self: flex-start;
}
.unread-dot {
  background: var(--van-danger-color);
  border-radius: 50%;
  height: 7px;
  position: absolute;
  right: 8px;
  top: 20px;
  width: 7px;
}
.unread .message-title strong {
  font-weight: 600;
}
.list-end {
  color: var(--van-text-color-3);
  font-size: 12px;
  padding: 16px;
  text-align: center;
}
.unread-total {
  color: var(--van-text-color-3);
  font-size: 11px;
  margin: 0;
  padding: 0 14px 12px;
  text-align: right;
}
</style>
