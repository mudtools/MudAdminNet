<script setup lang="ts">
import type { DocumentItem, DocumentPolicy } from '@mud/contracts/document';

import { onMounted, ref } from 'vue';
import { useRouter } from 'vue-router';

import {
  Button,
  Cell,
  CellGroup,
  Empty,
  Field,
  Icon,
  List,
  PullRefresh,
  showToast,
  Tag,
} from '@/adapters/mobile-ui';
import { useDocumentApi } from '@/api/documents';
import ErrorState from '@/components/ErrorState.vue';
import PageHeader from '@/components/PageHeader.vue';
import { errorMessage } from '@/utils/errors';
import { formatDateTime } from '@/utils/format';
import { documentStatusTag, formatFileSize } from '@mud/foundation/document';

const router = useRouter();
const api = useDocumentApi();

const policy = ref<DocumentPolicy>();
const categoryId = ref<string>();
const keyword = ref('');
const items = ref<DocumentItem[]>([]);
const pageNum = ref(1);
const pageSize = 15;
const total = ref(0);
const loading = ref(false);
const refreshing = ref(false);
const finished = ref(false);
const loadError = ref('');
const uploading = ref(false);
const fileInput = ref<HTMLInputElement>();
let sequence = 0;

async function loadPolicy() {
  try {
    policy.value = await api.documentPolicy();
    const categories = await api.documentCategoryTree();
    categoryId.value ||= categories[0]?.id;
  } catch (error) {
    showToast({ message: errorMessage(error), type: 'fail' });
  }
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
  loadError.value = '';
  try {
    const page = await api.documentList({
      keyword: keyword.value.trim() || undefined,
      pageNum: pageNum.value,
      pageSize,
      scope: 'mine',
    });
    if (current !== sequence) return;
    items.value.push(...page.rows);
    total.value = page.total;
    pageNum.value += 1;
    finished.value = items.value.length >= page.total;
  } catch (error) {
    if (current !== sequence) return;
    loadError.value = errorMessage(error);
  } finally {
    loading.value = false;
    refreshing.value = false;
  }
}

function reset() {
  void load(true);
}

function openDetail(item: DocumentItem) {
  void router.push({ name: 'document-detail', params: { id: item.id } });
}

function triggerUpload() {
  fileInput.value?.click();
}

async function handleFile(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = '';
  if (!file) return;
  if (!categoryId.value) {
    showToast({ message: '请先在管理端创建文档分类', type: 'fail' });
    return;
  }
  const maxBytes = Number(policy.value?.maxUploadBytes) || 100 * 1024 * 1024;
  if (file.size > maxBytes) {
    showToast({
      message: `文件不能超过 ${formatFileSize(maxBytes)}`,
      type: 'fail',
    });
    return;
  }

  uploading.value = true;
  try {
    await api.documentUpload({
      categoryId: categoryId.value,
      file,
      tagIds: [],
    });
    showToast({ message: '上传成功' });
    await load(true);
  } catch (error) {
    showToast({ message: errorMessage(error), type: 'fail' });
  } finally {
    uploading.value = false;
  }
}

function formatTime(value?: null | string) {
  return value ? formatDateTime(value) : '';
}

onMounted(async () => {
  await loadPolicy();
  await load(true);
});
</script>

<template>
  <div class="flex min-h-0 flex-col">
    <PageHeader title="我的文档" />
    <div class="flex gap-2 px-3 py-2">
      <Field
        v-model="keyword"
        class="flex-1"
        clearable
        placeholder="搜索名称或编号"
        @keyup.enter="reset"
      />
      <Button size="small" type="primary" @click="reset">搜索</Button>
      <Button
        :loading="uploading"
        size="small"
        type="primary"
        @click="triggerUpload"
      >
        <template #icon><Icon name="plus" /></template>
        上传
      </Button>
      <input ref="fileInput" class="hidden" type="file" @change="handleFile" />
    </div>
    <div class="px-3 pb-1 text-xs text-gray-500">
      最近访问与收藏请从工作台入口进入
    </div>

    <ErrorState
      v-if="loadError && items.length === 0"
      :message="loadError"
      @retry="reset"
    />
    <PullRefresh
      v-else
      class="min-h-0 flex-1 overflow-auto"
      :model-value="refreshing"
      @update:model-value="
        (value: boolean) => {
          refreshing = value;
          if (value) reset();
        }
      "
      @refresh="reset"
    >
      <CellGroup inset>
        <Cell
          v-for="item in items"
          :key="item.id"
          :label="`${formatFileSize(item.fileSize)} · ${formatTime(item.updateTime)}`"
          is-link
          :title="item.name"
          @click="openDetail(item)"
        >
          <template #value>
            <Tag
              :color="
                documentStatusTag(item.status).color === 'green'
                  ? 'success'
                  : documentStatusTag(item.status).color === 'gold'
                    ? 'warning'
                    : 'default'
              "
            >
              {{ documentStatusTag(item.status).label }}
            </Tag>
          </template>
        </Cell>
      </CellGroup>
      <List
        :finished="finished"
        :loading="loading"
        finished-text="没有更多文档"
        @load="load()"
      >
        <Empty v-if="items.length === 0 && !loading" description="暂无文档" />
      </List>
      <div class="px-3 py-2 text-center text-xs text-gray-400">
        共 {{ total }} 个文档
      </div>
    </PullRefresh>
  </div>
</template>
