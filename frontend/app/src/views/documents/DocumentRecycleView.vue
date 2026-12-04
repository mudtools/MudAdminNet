<script setup lang="ts">
import type {
  DocumentRecycleItem,
  DocumentRecyclePolicy,
} from '@mud/contracts/document';

import { computed, onMounted, ref } from 'vue';

import {
  Button,
  Cell,
  CellGroup,
  Dialog,
  Empty,
  List,
  PullRefresh,
  showToast,
  Tag,
} from '@/adapters/mobile-ui';
import { useDocumentApi } from '@/api/documents';
import ErrorState from '@/components/ErrorState.vue';
import PageHeader from '@/components/PageHeader.vue';
import { errorMessage } from '@/utils/errors';
import { formatFileSize } from '@mud/foundation/document';

const api = useDocumentApi();

const policy = ref<DocumentRecyclePolicy>();
const items = ref<DocumentRecycleItem[]>([]);
const pageNum = ref(1);
const pageSize = 15;
const loading = ref(false);
const refreshing = ref(false);
const finished = ref(false);
const error = ref('');
let sequence = 0;

const retentionDays = computed(() => policy.value?.recycleRetentionDays ?? 0);

const policyText = computed(() =>
  retentionDays.value > 0
    ? `文档保留 ${retentionDays.value} 天，到期后自动清理。`
    : '回收站保留策略未配置。',
);

function remainingDays(item: DocumentRecycleItem) {
  if (!retentionDays.value) return '-';
  const deletedAt = new Date(item.deletedTime).getTime();
  const elapsed = Number.isNaN(deletedAt)
    ? 0
    : Math.floor((Date.now() - deletedAt) / 86_400_000);
  return `${Math.max(retentionDays.value - elapsed, 0)} 天`;
}

async function load(reset = false) {
  if (loading.value && !reset) return;
  if (reset) {
    sequence += 1;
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
  error.value = '';
  try {
    const page = await api.documentRecycleList({
      pageNum: pageNum.value,
      pageSize,
    });
    if (current !== sequence) return;
    items.value.push(...page.rows);
    pageNum.value += 1;
    finished.value = items.value.length >= page.total;
  } catch (caught) {
    if (current !== sequence) return;
    error.value = errorMessage(caught);
  } finally {
    loading.value = false;
    refreshing.value = false;
  }
}

async function loadPolicy() {
  try {
    policy.value = await api.documentRecyclePolicy();
  } catch {
    policy.value = undefined;
  }
}

async function restore(item: DocumentRecycleItem) {
  try {
    await Dialog.confirm({
      message: `确认恢复「${item.name}」？恢复后不会自动恢复分享链接。`,
      title: '恢复文档',
    });
    await api.documentRecycleRestore([item.id]);
    showToast({ message: '文档已恢复' });
    await load(true);
  } catch {
    // 用户取消不提示
  }
}

async function purge(item: DocumentRecycleItem) {
  try {
    await Dialog.confirm({
      confirmButtonColor: '#ee0a24',
      message: `彻底删除后不可恢复，确认删除「${item.name}」？`,
      title: '彻底删除',
    });
    await api.documentRecyclePurge([item.id]);
    showToast({ message: '文档已彻底删除' });
    await load(true);
  } catch (caught) {
    if (caught instanceof Error && caught.message) {
      showToast({ message: errorMessage(caught), type: 'fail' });
    }
  }
}

async function clearAll() {
  try {
    await Dialog.confirm({
      confirmButtonColor: '#ee0a24',
      message: '确认清空回收站？该操作不可恢复。',
      title: '清空回收站',
    });
    const count = await api.documentRecycleClear();
    showToast({ message: `已清空 ${count} 个文档` });
    await load(true);
  } catch (caught) {
    if (caught instanceof Error && caught.message) {
      showToast({ message: errorMessage(caught), type: 'fail' });
    }
  }
}

onMounted(async () => {
  await loadPolicy();
  await load(true);
});
</script>

<template>
  <div class="recycle-page">
    <PageHeader back title="我的回收站" />
    <div class="recycle-policy">{{ policyText }}</div>
    <div class="recycle-clear">
      <Button block danger size="small" type="primary" @click="clearAll">
        清空回收站
      </Button>
    </div>

    <ErrorState
      v-if="error && items.length === 0"
      :message="error"
      @retry="load(true)"
    />
    <PullRefresh
      v-else
      class="recycle-list"
      :model-value="refreshing"
      @update:model-value="
        (value: boolean) => {
          refreshing = value;
          if (value) void load(true);
        }
      "
      @refresh="load(true)"
    >
      <CellGroup inset>
        <Cell
          v-for="item in items"
          :key="item.id"
          :label="`${formatFileSize(item.fileSize)} · 剩余 ${remainingDays(item)}`"
          :title="item.name"
        >
          <template #value>
            <div class="recycle-actions">
              <Button size="mini" type="primary" @click.stop="restore(item)">
                恢复
              </Button>
              <Button size="mini" type="danger" @click.stop="purge(item)">
                删除
              </Button>
            </div>
          </template>
        </Cell>
      </CellGroup>
      <List
        :finished="finished"
        :loading="loading"
        finished-text="没有更多文档"
        @load="load()"
      >
        <Empty v-if="items.length === 0 && !loading" description="回收站为空" />
      </List>
      <div class="recycle-footer">
        <Tag>已删除文档</Tag>
      </div>
    </PullRefresh>
  </div>
</template>

<style scoped>
.recycle-page {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.recycle-policy {
  padding: 8px 12px;
  margin: 12px 16px 0;
  font-size: 12px;
  color: var(--mud-color-warning-text, #ad6800);
  background: var(--mud-color-warning-bg, #fffbe6);
  border-radius: 6px;
}

.recycle-clear {
  padding: 8px 16px;
}

.recycle-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.recycle-actions {
  display: flex;
  gap: 4px;
}

.recycle-footer {
  padding: 8px 12px;
  text-align: center;
}
</style>
