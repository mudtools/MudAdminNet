<script setup lang="ts">
import type {
  AiAgentVersionReference,
  AiKnowledge,
  AiKnowledgeDocument,
  AiKnowledgeLimits,
  AiKnowledgePreviewItem,
  AiKnowledgePreviewTrace,
  AiKnowledgeVectorSyncStatus,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';
import type { ResourceGrantConfig } from '@/api/security/resource-grant';

import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import {
  aiKnowledgeDocuments,
  aiKnowledgeDownload,
  aiKnowledgeGrants,
  aiKnowledgeLimits,
  aiKnowledgePreview,
  aiKnowledgeReferences,
  aiKnowledgeRemoveDocument,
  aiKnowledgeReprocess,
  aiKnowledgeUpload,
} from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { ResourceGrantEditor } from '@/components/resource-grant';
import { useResourceGrantSchema } from '@/hooks/use-resource-grant-schema';
import { downloadFileFromBlob } from '@/utils/download';
import { useAdminAiPlatform } from '@/views/ai/assistant/platform';
import { AiDialog } from '@mud/ai/views';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Drawer,
  Empty,
  Input,
  message,
  Modal,
  Popconfirm,
  Space,
  Spin,
  Switch,
  Table,
  TabPane,
  Tabs,
  Tag,
  Tooltip,
  Upload,
} from 'antdv-next';

import {
  countFailed,
  countReady,
  countSyncing,
  formatSize,
  statusColor,
  statusText as statusTextOf,
  vectorSyncColor,
  vectorSyncText as vectorSyncTextOf,
} from './helpers';
import KnowledgeChunksDrawer from './knowledge-chunks-drawer.vue';

const props = defineProps<{
  knowledge: AiKnowledge;
  open: boolean;
}>();
const emit = defineEmits<{
  editGrants: [knowledge: AiKnowledge];
  reload: [];
  'update:open': [value: boolean];
}>();
const router = useRouter();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

function openAgentReference(item: AiAgentVersionReference) {
  void router.push({
    path: '/ai/agent',
    query: {
      agentId: String(item.agentId),
      agentName: item.agentName,
      versionId: String(item.agentVersionId),
    },
  });
}

const { hasAccessByCodes } = useAccess();
const canListDocuments = computed(
  () =>
    hasAccessByCodes(['ai:knowledge:document:list']) &&
    props.knowledge.canQuery,
);
const canUpload = computed(
  () =>
    hasAccessByCodes(['ai:knowledge:document:upload']) &&
    props.knowledge.canEditDocuments,
);
const canRead = computed(
  () => hasAccessByCodes(['ai:knowledge:read']) && props.knowledge.canRead,
);
/** 问答自验：需要对话权限且知识库处于启用状态（停用后运行期不可召回） */
const canChat = computed(
  () => hasAccessByCodes(['ai:chat:use']) && props.knowledge.status === '0',
);
/**
 * 召回测试：后端 preview 要求 `ai:knowledge:query`（详情查询码），资源位为 ReadBit。
 * 与原文下载 `ai:knowledge:read` 解耦（PRD-07 DK-10），故单列。
 */
const canPreview = computed(
  () => hasAccessByCodes(['ai:knowledge:query']) && props.knowledge.canRead,
);
const canListReferences = computed(
  () =>
    hasAccessByCodes(['ai:knowledge:reference:list']) &&
    props.knowledge.canQuery,
);
const canReprocess = computed(
  () =>
    hasAccessByCodes(['ai:knowledge:document:reprocess']) &&
    props.knowledge.canEditDocuments,
);
const canRemoveDocument = computed(
  () =>
    hasAccessByCodes(['ai:knowledge:document:remove']) &&
    props.knowledge.canEditDocuments,
);
const canSetPermission = computed(
  () =>
    hasAccessByCodes(['ai:knowledge:permission:set']) &&
    props.knowledge.canManage,
);
const documents = ref<AiKnowledgeDocument[]>([]);
/** 文档计数以当前列表派生，保证轮询刷新后与表格同源；无列表权限时回退整库快照 */
const failedCount = computed(() =>
  canListDocuments.value
    ? countFailed(documents.value)
    : props.knowledge.failedDocumentCount,
);
const syncingCount = computed(() =>
  canListDocuments.value
    ? countSyncing(documents.value)
    : props.knowledge.syncingDocumentCount,
);
const readyCount = computed(() =>
  canListDocuments.value
    ? countReady(documents.value)
    : props.knowledge.readyDocumentCount,
);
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
const limits = ref<AiKnowledgeLimits | null>(null);
const error = ref('');
const acceptExtensions = computed(
  () => limits.value?.allowedExtensions.join(',') ?? '',
);
let timer: number | undefined;

/** 串行上传队列的逐文件结果；失败的保留文件引用供重试，不直接丢弃 */
interface UploadTaskResult {
  error?: string;
  file: File;
  name: string;
  status: 'failed' | 'success';
}
const uploadResults = ref<UploadTaskResult[]>([]);
const pendingUploads: File[] = [];
let uploadPumpRunning = false;

const hasActiveDocuments = computed(() =>
  documents.value.some(
    (document) =>
      document.status === 'Pending' ||
      document.status === 'Processing' ||
      document.vectorSyncStatus === 'Pending' ||
      document.vectorSyncStatus === 'Syncing',
  ),
);

const referenceGroups = computed(() =>
  [
    {
      key: 'Published',
      label: t('pages.system.aiKnowledge.publishedLabel'),
      color: 'green',
      items: references.value.filter((item) => item.status === 'Published'),
    },
    {
      key: 'Draft',
      label: t('pages.system.aiKnowledge.draftLabel'),
      color: 'orange',
      items: references.value.filter((item) => item.status === 'Draft'),
    },
    {
      key: 'Archived',
      label: t('pages.system.aiKnowledge.archivedLabel'),
      color: 'default',
      items: references.value.filter((item) => item.status === 'Archived'),
    },
  ].filter((group) => group.items.length > 0),
);

const previewQuery = ref('');
const previewLoading = ref(false);
const previewItems = ref<AiKnowledgePreviewItem[]>([]);
const previewElapsed = ref(0);
/** 是否请求并展示召回链路调试信息 */
const previewIncludeTrace = ref(false);
const previewTrace = ref<AiKnowledgePreviewTrace | null>(null);
/** 分段查看抽屉 */
const chunksOpen = ref(false);
const chunksDocument = ref<AiKnowledgeDocument | null>(null);
/** 引用定位目标分段 id；非空时打开分段抽屉即定位并高亮 */
const chunksFocusId = ref<ID | null>(null);
/** 自验页签：仅有对话权限时默认落到「问答自验」 */
const verifyTab = ref('preview');
const aiPlatform = useAdminAiPlatform();

/** 引用点击：在本抽屉内打开该文档的分段，避免自验时再跳页面 */
const panelPlatform = computed(() => ({
  ...aiPlatform,
  openCitationSource: (citation: {
    chunkId: number | string;
    documentId: number | string;
  }) => {
    // 分段正文需要 ai:knowledge:read + ReadBit；无读权限时只保留片段展示，不打开分段
    if (!canRead.value) {
      return;
    }
    const target = documents.value.find(
      (item) => String(item.id) === String(citation.documentId),
    );
    if (target) {
      openChunks(target, citation.chunkId);
    }
  },
}));

const chatGate = computed(() => {
  if (!canChat.value) {
    return t('pages.system.aiKnowledge.chatNoPermission');
  }
  if (!props.knowledge.canRead) {
    return t('pages.system.aiKnowledge.chatNoReadPermission');
  }
  if (readyCount.value === 0) {
    return t('pages.system.aiKnowledge.chatNoReadyDocuments');
  }
  return '';
});

function openChunks(document: AiKnowledgeDocument, chunkId?: ID) {
  chunksDocument.value = document;
  chunksFocusId.value = chunkId ?? null;
  chunksOpen.value = true;
}

async function runPreview() {
  if (!previewQuery.value.trim()) {
    window.message.warning(t('pages.system.aiKnowledge.previewQueryRequired'));
    return;
  }
  previewLoading.value = true;
  try {
    const result = await aiKnowledgePreview({
      knowledgeIds: [props.knowledge.id],
      query: previewQuery.value.trim(),
      topK: 5,
      threshold: 0.2,
      includeTrace: previewIncludeTrace.value,
    });
    previewItems.value = result.items;
    previewElapsed.value = result.elapsedMilliseconds;
    previewTrace.value = result.trace ?? null;
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.previewFailed'),
    );
  } finally {
    previewLoading.value = false;
  }
}

const columns = computed(() => [
  {
    title: t('pages.system.aiKnowledge.columnFile'),
    dataIndex: 'fileName',
    key: 'fileName',
    ellipsis: true,
  },
  {
    title: t('pages.system.aiKnowledge.columnSize'),
    dataIndex: 'fileSize',
    key: 'fileSize',
    width: 100,
  },
  {
    title: t('pages.common.status'),
    dataIndex: 'status',
    key: 'status',
    width: 110,
  },
  {
    title: t('pages.system.aiKnowledge.columnVectorSync'),
    dataIndex: 'vectorSyncStatus',
    key: 'vectorSyncStatus',
    width: 110,
  },
  {
    title: t('pages.system.aiKnowledge.columnChunk'),
    dataIndex: 'chunkCount',
    key: 'chunkCount',
    width: 75,
  },
  {
    title: t('pages.system.aiKnowledge.columnRetry'),
    dataIndex: 'attempts',
    key: 'attempts',
    width: 75,
  },
  {
    title: t('pages.system.aiKnowledge.columnIndexedAt'),
    dataIndex: 'indexedAt',
    key: 'indexedAt',
    width: 170,
  },
  { title: t('pages.common.action'), key: 'action', width: 240 },
]);
/** 文档列表本地分页（后端 documents 接口仍返回全量，PRD-07 DK-04 管理端不在本期） */
const docPagination = computed(() => ({
  pageSize: 20,
  showSizeChanger: true,
}));

function statusText(status: string) {
  return statusTextOf(t, status);
}

function vectorSyncText(status: AiKnowledgeVectorSyncStatus) {
  return vectorSyncTextOf(t, status);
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
    error.value =
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.documentsLoadFailed');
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
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.detailGrantsLoadFailed');
  } finally {
    grantsLoading.value = false;
  }
}

async function load() {
  loading.value = true;
  try {
    limits.value = await aiKnowledgeLimits().catch(() => null);
    await loadDocuments();
    if (canListReferences.value) {
      try {
        references.value = await aiKnowledgeReferences(props.knowledge.id);
      } catch {
        // 引用加载失败不阻断文档与授权摘要装配
        references.value = [];
      }
    } else {
      references.value = [];
    }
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

function beforeUpload(file: File) {
  const current = limits.value;
  if (!current) {
    return true;
  }
  const extension = `.${file.name.split('.').pop()?.toLowerCase() ?? ''}`;
  if (!current.allowedExtensions.includes(extension)) {
    message.error(
      t('pages.system.aiKnowledge.fileTypeUnsupported', {
        types: current.allowedExtensions.join('、'),
      }),
    );
    return false;
  }
  if (file.size > current.maxDocumentBytes) {
    const maxMb = (current.maxDocumentBytes / 1024 / 1024).toFixed(1);
    message.error(t('pages.system.aiKnowledge.fileTooLarge', { size: maxMb }));
    return false;
  }
  return true;
}

function enqueueUpload(file: File) {
  pendingUploads.push(file);
  void pumpUploads();
}

function handleUpload(options: { file: Blob | string }) {
  if (!(options.file instanceof Blob)) {
    return;
  }
  const file = options.file as File;
  // 同名同大小文件疑似重复，先确认再入队
  const duplicated = documents.value.some(
    (doc) => doc.fileName === file.name && doc.fileSize === file.size,
  );
  if (duplicated) {
    Modal.confirm({
      content: t('pages.system.aiKnowledge.duplicateUploadTip'),
      onOk: () => enqueueUpload(file),
      title: t('pages.system.aiKnowledge.uploadDocument'),
    });
    return;
  }
  enqueueUpload(file);
}

/** 串行消费上传队列：逐个上传并记录结果，全部结束后统一刷新一次列表 */
async function pumpUploads() {
  if (uploadPumpRunning) {
    return;
  }
  uploadPumpRunning = true;
  uploading.value = true;
  let succeeded = 0;
  try {
    while (pendingUploads.length > 0) {
      const file = pendingUploads.shift()!;
      try {
        await aiKnowledgeUpload(props.knowledge.id, file);
        uploadResults.value.push({
          file,
          name: file.name,
          status: 'success',
        });
        succeeded += 1;
      } catch (caught) {
        uploadResults.value.push({
          error:
            caught instanceof Error
              ? caught.message
              : t('pages.system.aiKnowledge.uploadFailed'),
          file,
          name: file.name,
          status: 'failed',
        });
      }
    }
    if (succeeded > 0) {
      // 成功项已刷新进文档列表，上传记录面板仅保留失败项供重试
      uploadResults.value = uploadResults.value.filter(
        (task) => task.status === 'failed',
      );
      message.success(
        t('pages.system.aiKnowledge.uploadSuccess', { count: succeeded }),
      );
      await load();
      emit('reload');
    }
  } finally {
    uploadPumpRunning = false;
    uploading.value = false;
    // 兜底：退出循环后若期间又有文件入队（标志复位窗口），继续消费，避免漏传
    if (pendingUploads.length > 0) {
      void pumpUploads();
    }
  }
}

function retryUpload(index: number) {
  const task = uploadResults.value[index];
  if (!task) {
    return;
  }
  uploadResults.value.splice(index, 1);
  pendingUploads.push(task.file);
  void pumpUploads();
}

function clearUploadResults() {
  uploadResults.value = [];
}

async function handleReprocess(document: AiKnowledgeDocument) {
  try {
    await aiKnowledgeReprocess(props.knowledge.id, document.id);
    message.success(t('pages.system.aiKnowledge.reprocessSubmitted'));
    await load();
    emit('reload');
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.reprocessFailed'),
    );
  }
}

async function handleRemove(document: AiKnowledgeDocument) {
  try {
    await aiKnowledgeRemoveDocument(props.knowledge.id, document.id);
    message.success(t('pages.system.aiKnowledge.removedMessage'));
    await load();
    emit('reload');
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.removeFailed'),
    );
  }
}

async function handleDownload(document: AiKnowledgeDocument) {
  try {
    const blob = await aiKnowledgeDownload(props.knowledge.id, document.id);
    downloadFileFromBlob({ fileName: document.fileName, source: blob });
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.downloadFailed'),
    );
  }
}

watch(
  [() => props.open, () => props.knowledge.id],
  async ([open]) => {
    if (timer) {
      window.clearInterval(timer);
      timer = undefined;
    }
    if (!open) {
      documents.value = [];
      references.value = [];
      grantsConfig.value = null;
      grantsError.value = '';
      return;
    }
    // 无原文读取权限时「召回测试」不可用，直接落到「问答自验」
    verifyTab.value = canPreview.value ? 'preview' : 'chat';
    try {
      await load();
    } catch {
      // 兜底：load 内部已按子请求隔离，此处防止意外 rejection 冒泡
    }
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
    :title="
      $t('pages.system.aiKnowledge.detailTitle', { name: knowledge.name })
    "
    :size="960"
    destroy-on-close
    @close="emit('update:open', false)"
  >
    <Alert
      class="mb-4"
      :message="$t('pages.system.aiKnowledge.uploadAlert')"
      type="info"
      show-icon
    />
    <Alert
      v-if="!limits && !loading"
      class="mb-4"
      :message="$t('pages.system.aiKnowledge.limitsUnavailable')"
      type="warning"
      show-icon
    />
    <Alert
      v-if="failedCount > 0"
      class="mb-4"
      :message="
        $t('pages.system.aiKnowledge.failedDocsAlert', { count: failedCount })
      "
      type="warning"
      show-icon
    />
    <Alert
      v-else-if="syncingCount > 0"
      class="mb-4"
      :message="
        $t('pages.system.aiKnowledge.syncingDocsAlert', {
          count: syncingCount,
        })
      "
      type="info"
      show-icon
    />
    <Alert
      v-if="knowledge.status === '1'"
      class="mb-4"
      :message="$t('pages.system.aiKnowledge.disabledAlert')"
      type="warning"
      show-icon
    />
    <Alert v-if="error" class="mb-4" :message="error" type="error" show-icon />
    <div class="mb-3 flex items-center justify-between gap-3">
      <div class="text-base font-medium">
        {{ $t('pages.system.aiKnowledge.documentList') }}
      </div>
      <Upload
        v-if="canUpload"
        :accept="acceptExtensions"
        :before-upload="beforeUpload"
        :custom-request="handleUpload"
        :disabled="uploading"
        :show-upload-list="false"
        multiple
      >
        <Button type="primary" :loading="uploading">
          {{ $t('pages.system.aiKnowledge.uploadDocument') }}
        </Button>
      </Upload>
    </div>
    <div
      v-if="uploadResults.length > 0"
      class="bg-muted/30 mb-3 space-y-1 rounded-lg px-3 py-2"
    >
      <div class="flex items-center justify-between">
        <span class="text-muted-foreground text-xs">
          {{
            $t('pages.system.aiKnowledge.uploadBatch', {
              count: uploadResults.length,
            })
          }}
        </span>
        <Button size="small" type="link" @click="clearUploadResults">
          {{ $t('pages.system.aiKnowledge.clearRecords') }}
        </Button>
      </div>
      <div
        v-for="(task, index) in uploadResults"
        :key="`${task.name}-${index}`"
        class="flex items-center justify-between gap-2 text-xs"
      >
        <span class="min-w-0 flex-1 truncate">{{ task.name }}</span>
        <Tag v-if="task.status === 'success'" color="green">
          {{ $t('pages.system.aiKnowledge.success') }}
        </Tag>
        <template v-else>
          <span class="min-w-0 flex-1 truncate text-red-500">
            {{ task.error }}
          </span>
          <Button size="small" type="link" @click="retryUpload(index)">
            {{ $t('pages.system.aiKnowledge.retry') }}
          </Button>
        </template>
      </div>
    </div>
    <Spin :spinning="loading">
      <Table
        v-if="canListDocuments"
        :columns="columns"
        :data-source="documents"
        :pagination="docPagination"
        row-key="id"
        size="small"
      >
        <template #emptyText>
          <Empty
            :description="$t('pages.system.aiKnowledge.documentsEmptyHint')"
          />
        </template>
        <template #bodyCell="{ column, record }">
          <template v-if="column.key === 'fileName'">
            <div class="min-w-0">
              <div class="truncate font-medium">{{ record.fileName }}</div>
              <div class="text-muted-foreground text-xs">
                {{
                  $t('pages.system.aiKnowledge.generationLabel', {
                    generation: record.indexGeneration,
                  })
                }}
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
              <Tag :color="vectorSyncColor(record.vectorSyncStatus)">
                {{ vectorSyncText(record.vectorSyncStatus) }}
              </Tag>
            </Tooltip>
            <Tag v-else :color="vectorSyncColor(record.vectorSyncStatus)">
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
                @click="openChunks(record)"
              >
                {{ $t('pages.system.aiKnowledge.viewChunks') }}
              </Button>
              <Button
                v-if="canRead && record.status === 'Ready'"
                size="small"
                type="link"
                @click="handleDownload(record)"
              >
                {{ $t('pages.common.download') }}
              </Button>
              <Popconfirm
                v-if="record.status === 'Failed' || record.status === 'Ready'"
                :title="$t('pages.system.aiKnowledge.reprocessConfirm')"
                @confirm="handleReprocess(record)"
              >
                <Button v-if="canReprocess" size="small" type="link">
                  {{ $t('pages.system.aiKnowledge.reprocessAction') }}
                </Button>
              </Popconfirm>
              <Popconfirm
                :title="$t('pages.system.aiKnowledge.removeDocConfirm')"
                @confirm="handleRemove(record)"
              >
                <Button
                  v-if="canRemoveDocument"
                  danger
                  size="small"
                  type="link"
                >
                  {{ $t('pages.common.delete') }}
                </Button>
              </Popconfirm>
            </Space>
          </template>
        </template>
      </Table>
      <Empty
        v-else-if="!loading"
        :description="$t('pages.system.aiKnowledge.noPermission')"
      />
    </Spin>

    <template v-if="canListReferences">
      <div class="mt-6 text-base font-medium">
        {{ $t('pages.system.aiKnowledge.agentReferences') }}
      </div>
      <div
        v-if="referenceGroups.length === 0"
        class="text-muted-foreground mt-3 text-sm"
      >
        {{ $t('pages.system.aiKnowledge.noReferences') }}
      </div>
      <div v-for="group in referenceGroups" :key="group.key" class="mt-4">
        <div class="mb-2 flex items-center gap-2">
          <Tag :color="group.color">{{ group.label }}</Tag>
          <span class="text-muted-foreground text-xs">{{
            $t('pages.system.aiKnowledge.versionCount', {
              count: group.items.length,
            })
          }}</span>
        </div>
        <div class="space-y-2">
          <div
            v-for="item in group.items"
            :key="item.agentVersionId"
            class="bg-muted/40 hover:bg-muted flex cursor-pointer items-center justify-between gap-3 rounded-lg px-3 py-2"
            :title="$t('pages.system.aiKnowledge.clickAgent')"
            @click="openAgentReference(item)"
          >
            <div class="min-w-0">
              <div class="truncate font-medium">{{ item.agentName }}</div>
              <div class="text-muted-foreground truncate text-xs">
                {{ item.agentKey }} ·
                {{
                  $t('pages.system.aiKnowledge.versionLabel', {
                    version: item.versionNo,
                  })
                }}
              </div>
            </div>
            <Tag :color="group.color">{{ group.label }}</Tag>
          </div>
        </div>
      </div>
    </template>

    <Tabs
      v-if="canPreview || canChat"
      v-model:active-key="verifyTab"
      class="mt-6"
    >
      <TabPane
        v-if="canPreview"
        key="preview"
        :tab="$t('pages.system.aiKnowledge.recallTest')"
      >
        <div class="space-y-2">
          <Input.TextArea
            v-model:value="previewQuery"
            :rows="2"
            :maxlength="500"
            :placeholder="$t('pages.system.aiKnowledge.previewPlaceholder')"
          />
          <div class="flex items-center gap-3">
            <Button
              :loading="previewLoading"
              type="primary"
              @click="runPreview"
            >
              {{ $t('pages.system.aiKnowledge.runPreview') }}
            </Button>
            <span class="text-muted-foreground flex items-center gap-1 text-xs">
              <Switch v-model:checked="previewIncludeTrace" size="small" />
              {{ $t('pages.system.aiKnowledge.showTrace') }}
            </span>
            <span
              v-if="previewElapsed > 0"
              class="text-muted-foreground text-xs"
            >
              {{
                $t('pages.system.aiKnowledge.elapsed', {
                  time: previewElapsed,
                })
              }}
            </span>
          </div>
          <div
            v-if="previewTrace"
            class="bg-muted/30 mt-2 rounded-lg px-3 py-2"
          >
            <div class="text-muted-foreground mb-1 text-xs">
              {{ $t('pages.system.aiKnowledge.channels') }}
            </div>
            <div class="flex flex-wrap gap-2">
              <Tooltip
                v-for="channel in previewTrace.channels"
                :key="channel.channel"
                :title="channel.fallbackReason ?? ''"
              >
                <Tag :color="channel.fallbackReason ? 'orange' : 'blue'">
                  {{ channel.channel }} · {{ channel.hitCount }}
                </Tag>
              </Tooltip>
            </div>
            <div class="text-muted-foreground mt-3 mb-1 text-xs">
              {{ $t('pages.system.aiKnowledge.stages') }}
            </div>
            <div class="flex flex-wrap gap-2">
              <Tooltip
                v-for="stage in previewTrace.stages"
                :key="stage.stage"
                :title="stage.note ?? ''"
              >
                <Tag :color="stage.note ? 'orange' : 'default'">
                  {{ stage.stage }} {{ stage.before }} → {{ stage.after }}
                </Tag>
              </Tooltip>
            </div>
          </div>
          <div v-if="previewItems.length > 0" class="mt-2 space-y-2">
            <div
              v-for="item in previewItems"
              :key="item.chunkId"
              class="bg-muted/40 rounded-lg px-3 py-2"
            >
              <div class="flex items-center justify-between gap-2">
                <span class="truncate text-sm font-medium">
                  {{ item.fileName }}
                </span>
                <Tag color="blue">{{ item.score.toFixed(3) }}</Tag>
              </div>
              <div
                class="text-muted-foreground mt-1 line-clamp-3 text-xs whitespace-pre-wrap"
              >
                {{ item.snippet }}
              </div>
              <div
                v-if="
                  item.heading ||
                  item.endPosition > item.startPosition ||
                  item.page
                "
                class="text-muted-foreground mt-1 flex flex-wrap gap-x-3 text-xs"
              >
                <span v-if="item.heading">
                  {{ $t('pages.system.aiKnowledge.headingLabel')
                  }}{{ item.heading }}
                </span>
                <span v-if="item.endPosition > item.startPosition">
                  {{
                    $t('pages.system.aiKnowledge.positionLabel', {
                      start: item.startPosition,
                      end: item.endPosition,
                    })
                  }}
                </span>
                <span v-if="item.page">
                  {{
                    $t('pages.system.aiKnowledge.pageLabel', {
                      page: item.page,
                    })
                  }}
                </span>
              </div>
            </div>
          </div>
          <Empty
            v-else-if="previewElapsed > 0 && !previewLoading"
            :description="$t('pages.system.aiKnowledge.noPreview')"
          />
        </div>
      </TabPane>
      <TabPane
        v-if="canChat"
        key="chat"
        :tab="$t('pages.system.aiKnowledge.chatVerify')"
      >
        <Alert v-if="chatGate" :message="chatGate" show-icon type="warning" />
        <div v-else class="h-[560px] min-h-0">
          <AiDialog
            embedded
            :knowledge-base-id="knowledge.id"
            :platform="panelPlatform"
            :scope-name="knowledge.name"
            :show-session-sidebar="false"
          />
        </div>
      </TabPane>
    </Tabs>

    <template v-if="canSetPermission">
      <div class="mt-6 mb-3 flex items-center justify-between">
        <div class="text-base font-medium">
          {{ $t('pages.system.aiKnowledge.grantsSummary') }}
        </div>
        <Button size="small" @click="emit('editGrants', knowledge)">
          {{ $t('pages.system.aiKnowledge.manageGrantsAction') }}
        </Button>
      </div>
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

    <KnowledgeChunksDrawer
      v-model:open="chunksOpen"
      :document="chunksDocument"
      :focus-chunk-id="chunksFocusId"
      :knowledge-id="knowledge.id"
    />
  </Drawer>
</template>
