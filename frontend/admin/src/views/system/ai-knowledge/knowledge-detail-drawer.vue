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
import {
  Alert,
  Button,
  Drawer,
  Empty,
  Input,
  message,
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

import KnowledgeChunksDrawer from './knowledge-chunks-drawer.vue';

const props = defineProps<{
  knowledge: AiKnowledge;
  open: boolean;
}>();
const emit = defineEmits<{
  reload: [];
  'update:open': [value: boolean];
}>();
const router = useRouter();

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
      label: '已发布',
      color: 'green',
      items: references.value.filter((item) => item.status === 'Published'),
    },
    {
      key: 'Draft',
      label: '草稿',
      color: 'orange',
      items: references.value.filter((item) => item.status === 'Draft'),
    },
    {
      key: 'Archived',
      label: '历史版本',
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
/** 自验页签：仅有对话权限时默认落到「问答自验」 */
const verifyTab = ref('preview');
const aiPlatform = useAdminAiPlatform();

/** 引用点击：在本抽屉内打开该文档的分段，避免自验时再跳页面 */
const panelPlatform = computed(() => ({
  ...aiPlatform,
  openCitationSource: (citation: { documentId: number | string }) => {
    const target = documents.value.find(
      (item) => String(item.id) === String(citation.documentId),
    );
    if (target) {
      openChunks(target);
    }
  },
}));

const chatGate = computed(() => {
  if (!canChat.value) {
    return '当前账号没有「AI 对话」权限（ai:chat:use），或知识库已停用';
  }
  if (!props.knowledge.canRead) {
    return '当前知识库未授予原文读取权限，无法自验问答';
  }
  if (props.knowledge.readyDocumentCount === 0) {
    return '暂无已就绪文档，请等待索引完成后再自验';
  }
  return '';
});

function openChunks(document: AiKnowledgeDocument) {
  chunksDocument.value = document;
  chunksOpen.value = true;
}

async function runPreview() {
  if (!previewQuery.value.trim()) {
    window.message.warning('请输入测试问题');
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
  } finally {
    previewLoading.value = false;
  }
}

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
  { title: '操作', key: 'action', width: 240 },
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
    limits.value = await aiKnowledgeLimits().catch(() => null);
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

function beforeUpload(file: File) {
  const current = limits.value;
  if (!current) {
    return true;
  }
  const extension = `.${file.name.split('.').pop()?.toLowerCase() ?? ''}`;
  if (!current.allowedExtensions.includes(extension)) {
    message.error(`仅支持 ${current.allowedExtensions.join('、')}`);
    return false;
  }
  if (file.size > current.maxDocumentBytes) {
    const maxMb = (current.maxDocumentBytes / 1024 / 1024).toFixed(1);
    message.error(`文件不能超过 ${maxMb} MB`);
    return false;
  }
  return true;
}

function handleUpload(options: { file: Blob | string }) {
  if (!(options.file instanceof Blob)) {
    return;
  }
  const file = options.file as File;
  pendingUploads.push(file);
  void pumpUploads();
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
          error: caught instanceof Error ? caught.message : '文档上传失败',
          file,
          name: file.name,
          status: 'failed',
        });
      }
    }
    if (succeeded > 0) {
      message.success(`已上传 ${succeeded} 个文档，进入索引队列`);
      await load();
      emit('reload');
    }
  } finally {
    uploadPumpRunning = false;
    uploading.value = false;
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
    verifyTab.value = canRead.value ? 'preview' : 'chat';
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
    destroy-on-close
    @close="emit('update:open', false)"
  >
    <Alert
      class="mb-4"
      message="文档上传后由后台任务抽取、分段和向量化；Pending / Processing / Syncing 状态每 5 秒自动刷新。"
      type="info"
      show-icon
    />
    <Alert
      v-if="knowledge.failedDocumentCount > 0"
      class="mb-4"
      :message="`有 ${knowledge.failedDocumentCount} 个文档索引失败，可能影响召回质量；请检查失败原因后重新索引。`"
      type="warning"
      show-icon
    />
    <Alert
      v-else-if="knowledge.syncingDocumentCount > 0"
      class="mb-4"
      :message="`有 ${knowledge.syncingDocumentCount} 个文档正在索引，完成后即可被召回。`"
      type="info"
      show-icon
    />
    <Alert
      v-if="knowledge.status === '1'"
      class="mb-4"
      message="知识库已停用：运行期不可被召回；授权配置保留，重新启用后自动恢复。"
      type="warning"
      show-icon
    />
    <Alert v-if="error" class="mb-4" :message="error" type="error" show-icon />
    <div class="mb-3 flex items-center justify-between gap-3">
      <div class="text-base font-medium">知识文档</div>
      <Upload
        v-if="canUpload"
        :accept="acceptExtensions"
        :before-upload="beforeUpload"
        :custom-request="handleUpload"
        :disabled="uploading"
        :show-upload-list="false"
        multiple
      >
        <Button type="primary" :loading="uploading">上传文档</Button>
      </Upload>
    </div>
    <div
      v-if="uploadResults.length > 0"
      class="bg-muted/30 mb-3 space-y-1 rounded-lg px-3 py-2"
    >
      <div class="flex items-center justify-between">
        <span class="text-muted-foreground text-xs">
          本次上传（{{ uploadResults.length }} 个文件）
        </span>
        <Button size="small" type="link" @click="clearUploadResults">
          清除记录
        </Button>
      </div>
      <div
        v-for="(task, index) in uploadResults"
        :key="`${task.name}-${index}`"
        class="flex items-center justify-between gap-2 text-xs"
      >
        <span class="min-w-0 flex-1 truncate">{{ task.name }}</span>
        <Tag v-if="task.status === 'success'" color="green">成功</Tag>
        <template v-else>
          <span class="min-w-0 flex-1 truncate text-red-500">
            {{ task.error }}
          </span>
          <Button size="small" type="link" @click="retryUpload(index)">
            重试
          </Button>
        </template>
      </div>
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
                @click="openChunks(record)"
              >
                分段
              </Button>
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
      <div
        v-if="referenceGroups.length === 0"
        class="text-muted-foreground mt-3 text-sm"
      >
        当前没有智能体草稿、发布版本或历史版本引用此知识库。
      </div>
      <div v-for="group in referenceGroups" :key="group.key" class="mt-4">
        <div class="mb-2 flex items-center gap-2">
          <Tag :color="group.color">{{ group.label }}</Tag>
          <span class="text-muted-foreground text-xs"
            >{{ group.items.length }} 个版本</span
          >
        </div>
        <div class="space-y-2">
          <div
            v-for="item in group.items"
            :key="item.agentVersionId"
            class="bg-muted/40 hover:bg-muted flex cursor-pointer items-center justify-between gap-3 rounded-lg px-3 py-2"
            title="点击查看智能体"
            @click="openAgentReference(item)"
          >
            <div class="min-w-0">
              <div class="truncate font-medium">{{ item.agentName }}</div>
              <div class="text-muted-foreground truncate text-xs">
                {{ item.agentKey }} · 版本 {{ item.versionNo }}
              </div>
            </div>
            <Tag :color="group.color">{{ group.label }}</Tag>
          </div>
        </div>
      </div>
    </template>

    <Tabs v-if="canRead || canChat" v-model:active-key="verifyTab" class="mt-6">
      <TabPane v-if="canRead" key="preview" tab="召回测试">
        <div class="space-y-2">
          <Input.TextArea
            v-model:value="previewQuery"
            :rows="2"
            :maxlength="500"
            placeholder="输入一个真实问题，查看当前知识库能召回哪些片段"
          />
          <div class="flex items-center gap-3">
            <Button
              :loading="previewLoading"
              type="primary"
              @click="runPreview"
            >
              测试召回
            </Button>
            <span class="text-muted-foreground flex items-center gap-1 text-xs">
              <Switch v-model:checked="previewIncludeTrace" size="small" />
              显示召回过程
            </span>
            <span
              v-if="previewElapsed > 0"
              class="text-muted-foreground text-xs"
            >
              耗时 {{ previewElapsed }} ms
            </span>
          </div>
          <div
            v-if="previewTrace"
            class="bg-muted/30 mt-2 rounded-lg px-3 py-2"
          >
            <div class="text-muted-foreground mb-1 text-xs">召回通道</div>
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
              后处理阶段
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
                <span v-if="item.heading">章节：{{ item.heading }}</span>
                <span v-if="item.endPosition > item.startPosition">
                  位置：{{ item.startPosition }}–{{ item.endPosition }}
                </span>
                <span v-if="item.page">第 {{ item.page }} 页</span>
              </div>
            </div>
          </div>
          <Empty
            v-else-if="previewElapsed > 0 && !previewLoading"
            description="没有召回结果，请尝试换一个问题或检查文档索引状态"
          />
        </div>
      </TabPane>
      <TabPane v-if="canChat" key="chat" tab="问答自验">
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

    <KnowledgeChunksDrawer
      v-model:open="chunksOpen"
      :document="chunksDocument"
      :knowledge-id="knowledge.id"
    />
  </Drawer>
</template>
