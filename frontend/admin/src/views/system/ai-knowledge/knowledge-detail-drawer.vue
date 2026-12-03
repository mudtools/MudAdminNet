<script setup lang="ts">
import type {
  AiAgentVersionReference,
  AiKnowledge,
  AiKnowledgeDocument,
  AiKnowledgeVectorSyncStatus,
} from '@/api/ai/knowledge/model';
import type { ResourceGrantConfig } from '@/api/security/resource-grant';

import { computed, onBeforeUnmount, ref, watch } from 'vue';

import {
  aiKnowledgeDocuments,
  aiKnowledgeDownload,
  aiKnowledgeGrants,
  aiKnowledgeReferences,
  aiKnowledgeRemoveDocument,
  aiKnowledgeReprocess,
  aiKnowledgeUpload,
} from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { ResourceGrantEditor } from '@/components/resource-grant';
import { useResourceGrantSchema } from '@/hooks/use-resource-grant-schema';
import { downloadFileFromBlob } from '@/utils/download';
import { formatDateTime } from '@mud/foundation';
import {
  Alert,
  Button,
  Drawer,
  Empty,
  message,
  Popconfirm,
  Space,
  Spin,
  Table,
  Tag,
  Tooltip,
  Upload,
} from 'antdv-next';

const props = defineProps<{
  knowledge: AiKnowledge;
  open: boolean;
}>();
const emit = defineEmits<{
  reload: [];
  'update:open': [value: boolean];
}>();

const { hasAccessByCodes } = useAccess();
const canListDocuments = computed(() =>
  hasAccessByCodes(['ai:knowledge:document:list']),
);
const canUpload = computed(() =>
  hasAccessByCodes(['ai:knowledge:document:upload']),
);
const canRead = computed(() => hasAccessByCodes(['ai:knowledge:read']));
const canListReferences = computed(() =>
  hasAccessByCodes(['ai:knowledge:reference:list']),
);
const canReprocess = computed(() =>
  hasAccessByCodes(['ai:knowledge:document:reprocess']),
);
const canRemoveDocument = computed(() =>
  hasAccessByCodes(['ai:knowledge:document:remove']),
);
const canSetPermission = computed(() =>
  hasAccessByCodes(['ai:knowledge:permission:set']),
);
const documents = ref<AiKnowledgeDocument[]>([]);
const references = ref<AiAgentVersionReference[]>([]);
const grantsConfig = ref<null | ResourceGrantConfig>(null);
const grantsLoading = ref(false);
const grantsError = ref('');
const {
  error: grantsSchemaError,
  load: loadGrantsSchema,
  schema: grantsSchema,
} = useResourceGrantSchema('ai:knowledge');
const loading = ref(false);
const uploading = ref(false);
const error = ref('');
let timer: number | undefined;

const hasActiveDocuments = computed(() =>
  documents.value.some(
    (document) =>
      document.status === 'Pending' ||
      document.status === 'Processing' ||
      document.vectorSyncStatus === 'Pending' ||
      document.vectorSyncStatus === 'Syncing',
  ),
);

const columns = [
  { title: '文件', dataIndex: 'fileName', key: 'fileName', ellipsis: true },
  { title: '大小', dataIndex: 'fileSize', key: 'fileSize', width: 100 },
  { title: '状态', dataIndex: 'status', key: 'status', width: 110 },
  {
    title: '向量同步',
    dataIndex: 'vectorSyncStatus',
    key: 'vectorSyncStatus',
    width: 110,
  },
  { title: '分段', dataIndex: 'chunkCount', key: 'chunkCount', width: 75 },
  { title: '重试', dataIndex: 'attempts', key: 'attempts', width: 75 },
  { title: '索引时间', dataIndex: 'indexedAt', key: 'indexedAt', width: 170 },
  { title: '操作', key: 'action', width: 190 },
];

function statusColor(status: string) {
  switch (status) {
    case 'Failed': {
      return 'red';
    }
    case 'Processing': {
      return 'blue';
    }
    case 'Ready': {
      return 'green';
    }
    default: {
      return 'gold';
    }
  }
}

function statusText(status: string) {
  switch (status) {
    case 'Failed': {
      return '失败';
    }
    case 'Processing': {
      return '索引中';
    }
    case 'Ready': {
      return '已就绪';
    }
    default: {
      return '待索引';
    }
  }
}

function vectorSyncText(status: AiKnowledgeVectorSyncStatus) {
  switch (status) {
    case 'Failed': {
      return '同步失败';
    }
    case 'Synced': {
      return '已同步';
    }
    case 'Syncing': {
      return '同步中';
    }
    default: {
      return '待同步';
    }
  }
}

function formatSize(bytes: number) {
  if (bytes < 1024) {
    return `${bytes} B`;
  }
  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`;
  }
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

async function loadDocuments() {
  if (!canListDocuments.value) {
    documents.value = [];
    return;
  }
  try {
    documents.value = await aiKnowledgeDocuments(props.knowledge.id);
    error.value = '';
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : '文档列表加载失败';
  }
}

async function loadGrants() {
  if (!canSetPermission.value) {
    grantsConfig.value = null;
    return;
  }
  grantsLoading.value = true;
  grantsError.value = '';
  try {
    grantsConfig.value = await aiKnowledgeGrants(props.knowledge.id);
  } catch (caught) {
    grantsConfig.value = null;
    grantsError.value =
      caught instanceof Error ? caught.message : '授权摘要加载失败';
  } finally {
    grantsLoading.value = false;
  }
}

async function load() {
  loading.value = true;
  try {
    await loadDocuments();
    references.value = canListReferences.value
      ? await aiKnowledgeReferences(props.knowledge.id)
      : [];
    await Promise.all([loadGrants(), loadGrantsSchema()]);
  } finally {
    loading.value = false;
  }
}

function restartPolling() {
  if (timer) {
    window.clearInterval(timer);
    timer = undefined;
  }
  if (props.open && canListDocuments.value && hasActiveDocuments.value) {
    timer = window.setInterval(() => void loadDocuments(), 5000);
  }
}

async function handleUpload(options: { file: Blob | string }) {
  if (!(options.file instanceof Blob)) {
    return;
  }
  uploading.value = true;
  try {
    await aiKnowledgeUpload(props.knowledge.id, options.file);
    message.success('上传成功，文档已进入索引队列');
    await load();
    emit('reload');
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '文档上传失败');
  } finally {
    uploading.value = false;
  }
}

async function handleReprocess(document: AiKnowledgeDocument) {
  try {
    await aiKnowledgeReprocess(props.knowledge.id, document.id);
    message.success('已重新提交索引');
    await load();
    emit('reload');
  } catch (caught) {
    message.error(
      caught instanceof Error ? caught.message : '文档重新索引失败',
    );
  }
}

async function handleRemove(document: AiKnowledgeDocument) {
  try {
    await aiKnowledgeRemoveDocument(props.knowledge.id, document.id);
    message.success('文档已删除');
    await load();
    emit('reload');
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '文档删除失败');
  }
}

async function handleDownload(document: AiKnowledgeDocument) {
  try {
    const blob = await aiKnowledgeDownload(props.knowledge.id, document.id);
    downloadFileFromBlob({ fileName: document.fileName, source: blob });
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '文档下载失败');
  }
}

watch(
  () => props.open,
  async (open) => {
    if (timer) {
      window.clearInterval(timer);
      timer = undefined;
    }
    if (!open) {
      grantsConfig.value = null;
      grantsError.value = '';
      return;
    }
    await load();
    restartPolling();
  },
  { immediate: true },
);

watch(hasActiveDocuments, restartPolling);
onBeforeUnmount(() => {
  if (timer) {
    window.clearInterval(timer);
  }
});
</script>

<template>
  <Drawer
    :open="open"
    :title="`知识库 · ${knowledge.name}`"
    :size="960"
    @close="emit('update:open', false)"
  >
    <Alert
      class="mb-4"
      message="文档上传后由后台任务抽取、分段和向量化；Pending / Processing / Syncing 状态每 5 秒自动刷新。"
      type="info"
      show-icon
    />
    <Alert v-if="error" class="mb-4" :message="error" type="error" show-icon />
    <div class="mb-3 flex items-center justify-between gap-3">
      <div class="text-base font-medium">知识文档</div>
      <Upload
        v-if="canUpload"
        :custom-request="handleUpload"
        :disabled="uploading"
        :show-upload-list="false"
        accept=".txt,.md,.markdown,.csv,.json,.log,.xml,.yaml,.yml,.pdf,.docx,.xlsx"
      >
        <Button type="primary" :loading="uploading">上传文档</Button>
      </Upload>
    </div>
    <Spin :spinning="loading">
      <Table
        v-if="canListDocuments"
        :columns="columns"
        :data-source="documents"
        :pagination="false"
        row-key="id"
        size="small"
      >
        <template #bodyCell="{ column, record }">
          <template v-if="column.key === 'fileName'">
            <div class="min-w-0">
              <div class="truncate font-medium">{{ record.fileName }}</div>
              <div class="text-muted-foreground text-xs">
                第 {{ record.indexGeneration }} 代 ·
                {{ formatSize(record.fileSize) }}
              </div>
              <Tooltip v-if="record.lastError" :title="record.lastError">
                <div class="truncate text-xs text-red-500">
                  {{ record.lastError }}
                </div>
              </Tooltip>
            </div>
          </template>
          <template v-else-if="column.key === 'fileSize'">
            {{ formatSize(record.fileSize) }}
          </template>
          <template v-else-if="column.key === 'status'">
            <Tag :color="statusColor(record.status)">
              {{ statusText(record.status) }}
            </Tag>
          </template>
          <template v-else-if="column.key === 'vectorSyncStatus'">
            <Tooltip
              v-if="record.vectorSyncError"
              :title="record.vectorSyncError"
            >
              <Tag :color="statusColor(record.vectorSyncStatus)">
                {{ vectorSyncText(record.vectorSyncStatus) }}
              </Tag>
            </Tooltip>
            <Tag v-else :color="statusColor(record.vectorSyncStatus)">
              {{ vectorSyncText(record.vectorSyncStatus) }}
            </Tag>
          </template>
          <template v-else-if="column.key === 'indexedAt'">
            {{ formatTime(record.indexedAt) }}
          </template>
          <template v-else-if="column.key === 'action'">
            <Space size="small">
              <Button
                v-if="canRead && record.status === 'Ready'"
                size="small"
                type="link"
                @click="handleDownload(record)"
              >
                下载
              </Button>
              <Popconfirm
                v-if="record.status === 'Failed' || record.status === 'Ready'"
                title="重新索引会替换当前文档的全部分段，是否继续？"
                @confirm="handleReprocess(record)"
              >
                <Button v-if="canReprocess" size="small" type="link">
                  重新索引
                </Button>
              </Popconfirm>
              <Popconfirm
                title="删除文档及其全部分段？"
                @confirm="handleRemove(record)"
              >
                <Button
                  v-if="canRemoveDocument"
                  danger
                  size="small"
                  type="link"
                >
                  删除
                </Button>
              </Popconfirm>
            </Space>
          </template>
        </template>
      </Table>
      <Empty v-else-if="!loading" description="无权查看知识文档" />
    </Spin>

    <template v-if="canListReferences">
      <div class="mt-6 text-base font-medium">智能体引用</div>
      <div class="mt-3 space-y-2">
        <div
          v-for="item in references"
          :key="item.agentVersionId"
          class="bg-muted/40 flex items-center justify-between gap-3 rounded-lg px-3 py-2"
        >
          <div class="min-w-0">
            <div class="truncate font-medium">{{ item.agentName }}</div>
            <div class="text-muted-foreground truncate text-xs">
              {{ item.agentKey }} · 版本 {{ item.versionNo }} ·
              {{ item.status }}
            </div>
          </div>
          <Tag :color="item.status === 'Published' ? 'green' : 'purple'">
            {{ item.status === 'Published' ? '已发布' : '草稿' }}
          </Tag>
        </div>
        <div
          v-if="references.length === 0"
          class="text-muted-foreground text-sm"
        >
          当前没有启用的智能体草稿或发布版本引用此知识库。
        </div>
      </div>
    </template>

    <template v-if="canSetPermission">
      <div class="mt-6 mb-3 text-base font-medium">授权摘要（只读）</div>
      <Alert
        v-if="grantsError || grantsSchemaError"
        class="mb-3"
        :message="grantsError || grantsSchemaError"
        type="error"
        show-icon
      />
      <ResourceGrantEditor
        :config="grantsConfig"
        :descriptor="grantsSchema"
        :loading="grantsLoading"
        readonly
      />
    </template>
  </Drawer>
</template>
