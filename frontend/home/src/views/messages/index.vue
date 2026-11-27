<script setup lang="ts">
import type { MessageCategory, SysMessageVo } from '@/api/system/message';
import type { TabsProps } from 'antdv-next';

import { computed, onMounted, ref } from 'vue';
import { useRouter } from 'vue-router';

import {
  batchMarkMessageRead as batchMarkMessageReadRequest,
  getMessageBox,
  markMessageRead as markMessageReadRequest,
} from '@/api/system/message';
import {
  Alert,
  Badge,
  Button,
  Checkbox,
  Descriptions,
  DescriptionsItem,
  Drawer,
  Empty,
  message,
  Pagination,
  Spin,
  Tabs,
  Tag,
} from 'antdv-next';
import dayjs from 'dayjs';

import { MESSAGE_LINK_UNAVAILABLE_TEXT, resolveMessageLink } from './deep-link';

defineOptions({ name: 'MessageCenter' });

const PAGE_SIZE = 20;
const categoryLabels: Record<MessageCategory, string> = {
  notice: '公告',
  system: '系统通知',
  workflow: '工作流消息',
};
const categoryTabs: TabsProps['items'] = [
  { key: 'notice', label: categoryLabels.notice },
  { key: 'system', label: categoryLabels.system },
  { key: 'workflow', label: categoryLabels.workflow },
];

const router = useRouter();
const activeCategory = ref<MessageCategory>('notice');
const pageNum = ref(1);
const hasMore = ref(false);
const loading = ref(false);
const loadError = ref('');
const batchMarking = ref(false);
const messages = ref<SysMessageVo[]>([]);
const selectedIds = ref<string[]>([]);
const pendingReadIds = ref<string[]>([]);
const selectedMessage = ref<null | SysMessageVo>(null);
const unreadCounts = ref<Partial<Record<MessageCategory, number>>>({});
let loadSequence = 0;

const currentUnreadCount = computed(() =>
  Number(unreadCounts.value[activeCategory.value] ?? 0),
);
const selectableUnreadMessages = computed(() =>
  messages.value.filter(
    (item) => !item.isRead && !pendingReadIds.value.includes(item.messageId),
  ),
);
const selectedUnreadIds = computed(() =>
  selectableUnreadMessages.value
    .map((item) => item.messageId)
    .filter((id) => selectedIds.value.includes(id)),
);
const allUnreadSelected = computed({
  get: () =>
    selectableUnreadMessages.value.length > 0 &&
    selectedUnreadIds.value.length === selectableUnreadMessages.value.length,
  set: (checked: boolean) => {
    selectedIds.value = checked
      ? selectableUnreadMessages.value.map((item) => item.messageId)
      : [];
  },
});
const partiallySelected = computed(
  () => selectedUnreadIds.value.length > 0 && !allUnreadSelected.value,
);
const writesPending = computed(
  () => batchMarking.value || pendingReadIds.value.length > 0,
);
const paginationTotal = computed(() => {
  if (hasMore.value) {
    return pageNum.value * PAGE_SIZE + 1;
  }
  if (pageNum.value > 1 && messages.value.length === 0) {
    return pageNum.value * PAGE_SIZE;
  }
  return (pageNum.value - 1) * PAGE_SIZE + messages.value.length;
});
const deepLink = computed(() =>
  resolveMessageLink(router, selectedMessage.value?.path),
);

function isMessageCategory(value: string): value is MessageCategory {
  return value === 'notice' || value === 'system' || value === 'workflow';
}

function formatTime(value?: Date | null | string) {
  if (!value) {
    return '-';
  }
  const date = dayjs(value);
  return date.isValid() ? date.format('YYYY-MM-DD HH:mm') : '-';
}

function categoryName(category: MessageCategory | null) {
  return category ? (categoryLabels[category] ?? category) : '未分类';
}

function isPending(messageId: string) {
  return pendingReadIds.value.includes(messageId);
}

async function loadMessages() {
  const sequence = ++loadSequence;
  const category = activeCategory.value;
  loading.value = true;
  loadError.value = '';

  try {
    const result = await getMessageBox({
      category,
      pageNum: pageNum.value,
      pageSize: PAGE_SIZE,
    });
    if (sequence !== loadSequence) {
      return;
    }
    messages.value = result.list;
    hasMore.value = result.hasMore;
    unreadCounts.value = {
      ...unreadCounts.value,
      [category]: Number(result.unreadCount ?? 0),
    };
    if (selectedMessage.value) {
      selectedMessage.value =
        result.list.find(
          (item) => item.messageId === selectedMessage.value?.messageId,
        ) ?? selectedMessage.value;
    }
    selectedIds.value = [];
  } catch (cause) {
    if (sequence !== loadSequence) {
      return;
    }
    console.error(cause);
    loadError.value = '消息加载失败，请稍后重试。';
  } finally {
    if (sequence === loadSequence) {
      loading.value = false;
    }
  }
}

function handleCategoryChange(category: string) {
  if (
    !isMessageCategory(category) ||
    category === activeCategory.value ||
    writesPending.value
  ) {
    return;
  }
  activeCategory.value = category;
  pageNum.value = 1;
  messages.value = [];
  hasMore.value = false;
  selectedIds.value = [];
  selectedMessage.value = null;
  void loadMessages();
}

function handlePageChange(page: number) {
  if (
    page === pageNum.value ||
    page < 1 ||
    loading.value ||
    writesPending.value ||
    (!hasMore.value && page > pageNum.value)
  ) {
    return;
  }
  pageNum.value = page;
  messages.value = [];
  hasMore.value = false;
  selectedIds.value = [];
  selectedMessage.value = null;
  void loadMessages();
}

function toggleMessageSelection(
  messageId: string,
  event: { target: { checked: boolean } },
) {
  const selectable = selectableUnreadMessages.value.some(
    (item) => item.messageId === messageId,
  );
  if (!selectable) {
    return;
  }
  selectedIds.value = event.target.checked
    ? [...new Set([...selectedIds.value, messageId])]
    : selectedIds.value.filter((id) => id !== messageId);
}

function applyReadState(messageIds: string[]) {
  const idSet = new Set(messageIds);
  const readAt = formatTime(new Date());
  messages.value = messages.value.map((item) =>
    idSet.has(item.messageId) && !item.isRead
      ? { ...item, isRead: true, readAt: item.readAt ?? readAt }
      : item,
  );
  if (
    selectedMessage.value &&
    idSet.has(selectedMessage.value.messageId) &&
    !selectedMessage.value.isRead
  ) {
    selectedMessage.value = {
      ...selectedMessage.value,
      isRead: true,
      readAt: selectedMessage.value.readAt ?? readAt,
    };
  }
  selectedIds.value = selectedIds.value.filter((id) => !idSet.has(id));
}

async function markMessageRead(item: SysMessageVo) {
  if (item.isRead || isPending(item.messageId) || loading.value) {
    return;
  }
  pendingReadIds.value = [...pendingReadIds.value, item.messageId];
  try {
    const firstRead = await markMessageReadRequest(item.messageId);
    if (firstRead) {
      applyReadState([item.messageId]);
    }
    await loadMessages();
  } catch (cause) {
    console.error(cause);
    message.error('标记已读失败，请稍后重试。');
  } finally {
    pendingReadIds.value = pendingReadIds.value.filter(
      (id) => id !== item.messageId,
    );
  }
}

function openMessage(item: SysMessageVo) {
  if (loading.value || writesPending.value) {
    return;
  }
  selectedMessage.value = item;
  if (!item.isRead) {
    void markMessageRead(item);
  }
}

async function batchMarkSelected() {
  const messageIds = [...selectedUnreadIds.value];
  if (messageIds.length === 0 || batchMarking.value) {
    return;
  }
  batchMarking.value = true;
  try {
    const affected = await batchMarkMessageReadRequest(messageIds);
    if (Number(affected) === messageIds.length) {
      applyReadState(messageIds);
    }
    await loadMessages();
  } catch (cause) {
    console.error(cause);
    message.error('批量标记已读失败，请稍后重试。');
  } finally {
    batchMarking.value = false;
  }
}

async function openDeepLink() {
  const link = deepLink.value;
  if (!link) {
    return;
  }
  try {
    await router.push(link.fullPath);
    selectedMessage.value = null;
  } catch (cause) {
    console.error(cause);
    message.error('相关页面打开失败，请稍后重试。');
  }
}

onMounted(loadMessages);
</script>

<template>
  <div class="flex flex-col gap-4 p-4 lg:p-6">
    <header class="flex flex-wrap items-center justify-between gap-3">
      <div>
        <h1 class="m-0 text-2xl font-semibold">消息中心</h1>
        <p class="mt-2 text-[var(--ant-color-text-secondary)]">
          查看最近 30 天的公告、系统通知与工作流消息
        </p>
      </div>
      <div class="flex items-center gap-4">
        <Badge :count="currentUnreadCount" :overflow-count="99" show-zero>
          <span class="text-[var(--ant-color-text-secondary)]">未读消息</span>
        </Badge>
        <Button
          :disabled="writesPending"
          :loading="loading"
          @click="loadMessages"
        >
          刷新
        </Button>
      </div>
    </header>

    <Alert v-if="loadError" :message="loadError" show-icon type="error" />

    <Tabs
      :active-key="activeCategory"
      :items="categoryTabs"
      @change="handleCategoryChange"
    />

    <section
      aria-label="消息列表"
      class="rounded-xl border border-[var(--ant-color-border-secondary)] bg-[var(--ant-color-bg-container)]"
    >
      <div
        class="flex flex-wrap items-center justify-between gap-3 border-b border-[var(--ant-color-border-secondary)] p-4"
      >
        <Checkbox
          v-model:checked="allUnreadSelected"
          :disabled="
            loading || writesPending || selectableUnreadMessages.length === 0
          "
          :indeterminate="partiallySelected"
        >
          全选本页未读
        </Checkbox>
        <Button
          :disabled="selectedUnreadIds.length === 0"
          :loading="batchMarking"
          @click="batchMarkSelected"
        >
          批量已读{{
            selectedUnreadIds.length > 0
              ? `（${selectedUnreadIds.length}）`
              : ''
          }}
        </Button>
      </div>

      <Spin :spinning="loading">
        <Empty
          v-if="!loading && !loadError && messages.length === 0"
          :description="`暂无${categoryLabels[activeCategory]}`"
          :image="Empty.PRESENTED_IMAGE_SIMPLE"
          class="py-12"
        />
        <div
          v-else-if="messages.length > 0"
          class="divide-y divide-[var(--ant-color-border-secondary)]"
        >
          <article
            v-for="item in messages"
            :key="item.messageId"
            class="flex flex-col gap-3 p-4"
          >
            <div class="flex flex-wrap items-start justify-between gap-3">
              <div class="min-w-0 flex-1">
                <div class="flex flex-wrap items-center gap-2">
                  <Checkbox
                    :checked="selectedIds.includes(item.messageId)"
                    :disabled="
                      loading ||
                      writesPending ||
                      item.isRead ||
                      isPending(item.messageId)
                    "
                    @change="toggleMessageSelection(item.messageId, $event)"
                  />
                  <h2
                    class="m-0 text-base break-words"
                    :class="
                      item.isRead
                        ? 'font-medium text-[var(--ant-color-text)]'
                        : 'font-semibold text-[var(--ant-color-text)]'
                    "
                  >
                    {{ item.title || '无标题消息' }}
                  </h2>
                  <Tag :color="item.isRead ? 'default' : 'processing'">
                    {{ item.isRead ? '已读' : '未读' }}
                  </Tag>
                </div>
                <p
                  class="mt-2 text-sm break-words text-[var(--ant-color-text-secondary)]"
                >
                  {{ item.message || '暂无摘要' }}
                </p>
              </div>
              <time
                class="shrink-0 text-xs text-[var(--ant-color-text-secondary)]"
                :datetime="item.createTime || undefined"
              >
                {{ formatTime(item.createTime) }}
              </time>
            </div>
            <div class="flex flex-wrap items-center justify-between gap-3">
              <span class="text-xs text-[var(--ant-color-text-secondary)]">
                {{ categoryName(item.category) }}
                <template v-if="item.source"> · {{ item.source }}</template>
                <template v-if="item.type"> · {{ item.type }}</template>
              </span>
              <div class="flex items-center gap-2">
                <Button size="small" @click="openMessage(item)">
                  查看详情
                </Button>
                <Button
                  v-if="!item.isRead"
                  :disabled="loading || writesPending"
                  :loading="isPending(item.messageId)"
                  size="small"
                  @click="markMessageRead(item)"
                >
                  标记已读
                </Button>
              </div>
            </div>
          </article>
        </div>
      </Spin>

      <div
        v-if="hasMore || pageNum > 1"
        class="flex justify-end border-t border-[var(--ant-color-border-secondary)] p-4"
      >
        <Pagination
          :current="pageNum"
          :disabled="loading || writesPending"
          :page-size="PAGE_SIZE"
          :total="paginationTotal"
          simple
          @change="handlePageChange"
        />
      </div>
    </section>

    <Drawer
      :open="selectedMessage !== null"
      :title="selectedMessage?.title || '消息详情'"
      size="min(640px, 100vw)"
      @close="selectedMessage = null"
    >
      <div v-if="selectedMessage" class="flex flex-col gap-4">
        <Descriptions bordered :column="1" size="small">
          <DescriptionsItem label="分类">
            {{ categoryName(selectedMessage.category) }}
          </DescriptionsItem>
          <DescriptionsItem label="来源">
            {{ selectedMessage.source || '-' }}
          </DescriptionsItem>
          <DescriptionsItem label="类型">
            {{ selectedMessage.type || '-' }}
          </DescriptionsItem>
          <DescriptionsItem label="发送时间">
            {{ formatTime(selectedMessage.createTime) }}
          </DescriptionsItem>
          <DescriptionsItem label="状态">
            <Tag :color="selectedMessage.isRead ? 'default' : 'processing'">
              {{ selectedMessage.isRead ? '已读' : '未读' }}
            </Tag>
          </DescriptionsItem>
          <DescriptionsItem label="阅读时间">
            {{ formatTime(selectedMessage.readAt) }}
          </DescriptionsItem>
        </Descriptions>

        <section>
          <h3 class="m-0 mb-2 text-base font-semibold">消息内容</h3>
          <div
            class="rounded-lg bg-[var(--ant-color-fill-quaternary)] p-4 leading-6 break-words whitespace-pre-wrap text-[var(--ant-color-text)]"
          >
            {{
              selectedMessage.content ||
              selectedMessage.message ||
              '暂无详细内容'
            }}
          </div>
        </section>

        <Alert
          v-if="!deepLink"
          :message="MESSAGE_LINK_UNAVAILABLE_TEXT"
          show-icon
          type="warning"
        />
      </div>

      <template #footer>
        <div class="flex justify-end gap-2">
          <Button @click="selectedMessage = null">关闭</Button>
          <Button
            v-if="selectedMessage && !selectedMessage.isRead"
            :loading="isPending(selectedMessage.messageId)"
            type="primary"
            @click="markMessageRead(selectedMessage)"
          >
            标记已读
          </Button>
          <Button v-if="deepLink" type="primary" @click="openDeepLink">
            打开相关页面
          </Button>
        </div>
      </template>
    </Drawer>
  </div>
</template>
