<script setup lang="ts">
import type {
  AiKnowledgeChunkPipeline,
  AiKnowledgeWorkspace,
} from '@/api/ai/knowledge/model';
import type { TableColumnsType } from 'antdv-next';

import { computed, h, ref, watch } from 'vue';

import {
  aiKnowledgeBindPipeline,
  aiKnowledgeDeletePipeline,
  aiKnowledgePipelines,
} from '@/api/ai/knowledge';
import { useVbenDrawer, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { PlusOutlined, ReloadOutlined } from '@antdv-next/icons';
import { DataTable } from '@mud/ui/business/data-table';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Empty,
  message,
  Modal,
  Spin,
  Tag,
  Tooltip,
} from 'antdv-next';

import ChunkPipelineModalComponent from './components/chunk-pipeline-modal.vue';
import PipelineDetailDrawerComponent from './components/pipeline-detail-drawer.vue';
import { describePipeline, shortPipelineHash } from './utils/pipeline-utils';

const props = defineProps<{
  knowledge: AiKnowledgeWorkspace;
  /** 摘要计数变化时自增，驱动面板跟随轮询刷新 */
  refreshToken: number;
}>();

const emit = defineEmits<{ changed: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { hasAccessByCodes } = useAccess();
const canManage = computed(
  () => hasAccessByCodes(['ai:knowledge:edit']) && props.knowledge.canManage,
);

const rows = ref<AiKnowledgeChunkPipeline[]>([]);
const loading = ref(false);
const error = ref('');
const busyId = ref<null | string>(null);

const [ChunkPipelineModal, chunkPipelineModalApi] = useVbenModal({
  connectedComponent: ChunkPipelineModalComponent,
});

const [PipelineDetailDrawer, pipelineDetailApi] = useVbenDrawer({
  connectedComponent: PipelineDetailDrawerComponent,
});

const activeId = computed(() =>
  props.knowledge.activePipelineVersionId == null
    ? null
    : String(props.knowledge.activePipelineVersionId),
);

const activeRow = computed(
  () => rows.value.find((row) => String(row.id) === activeId.value) ?? null,
);

const effectiveText = computed(() => {
  if (!activeId.value || !props.knowledge.activePipelineName) {
    return t('pages.ai.knowledge.pipelineEffectiveLibrary');
  }
  const version = activeRow.value?.pipelineVersion;
  return t('pages.ai.knowledge.pipelineEffectivePipeline', {
    hash: shortPipelineHash(props.knowledge.activePipelineHash ?? null),
    kind: pipelineKindLabel(props.knowledge.activePipelineKind ?? null),
    name: props.knowledge.activePipelineName,
    version: version ?? '-',
  });
});

const columns = computed<TableColumnsType<AiKnowledgeChunkPipeline>>(() => [
  {
    dataIndex: 'name',
    ellipsis: true,
    title: t('pages.ai.knowledge.pipelineColumnTitle'),
    width: 200,
  },
  {
    dataIndex: 'kind',
    key: 'kind',
    title: t('pages.ai.knowledge.pipelineColumnKind'),
    width: 90,
    align: 'center',
  },
  {
    dataIndex: 'pipelineVersion',
    key: 'pipelineVersion',
    title: t('pages.ai.knowledge.pipelineColumnVersion'),
    width: 90,
    align: 'center',
  },
  {
    ellipsis: true,
    key: 'description',
    title: t('pages.ai.knowledge.pipelineColumnDescription'),
  },
  {
    key: 'hash',
    title: t('pages.ai.knowledge.pipelineColumnHash'),
    width: 150,
    align: 'center',
  },
  {
    key: 'action',
    title: t('pages.common.action'),
    width: 190,
    align: 'center',
  },
]);

function pipelineKindLabel(kind: null | string): string {
  return kind === 'dsl'
    ? t('pages.ai.knowledge.pipelineKindDsl')
    : t('pages.ai.knowledge.pipelineKindTemplate');
}

async function load(silent = false) {
  if (!silent) {
    loading.value = true;
  }
  error.value = '';
  try {
    rows.value = await aiKnowledgePipelines(props.knowledge.id);
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.pipelineLoadFailed');
  } finally {
    loading.value = false;
  }
}

watch(
  () => [props.knowledge.id, props.refreshToken],
  () => void load(true),
  { immediate: true },
);

async function bind(row: AiKnowledgeChunkPipeline) {
  busyId.value = String(row.id);
  try {
    await aiKnowledgeBindPipeline(props.knowledge.id, {
      pipelineVersionId: row.id,
      version: props.knowledge.version ?? 1,
    });
    message.success(t('pages.ai.knowledge.pipelineBound'));
    emit('changed');
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.pipelineBindFailed'),
    );
  } finally {
    busyId.value = null;
  }
}

async function unbind() {
  busyId.value = activeId.value;
  try {
    await aiKnowledgeBindPipeline(props.knowledge.id, {
      pipelineVersionId: null,
      version: props.knowledge.version ?? 1,
    });
    message.success(t('pages.ai.knowledge.pipelineUnbound'));
    emit('changed');
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.pipelineBindFailed'),
    );
  } finally {
    busyId.value = null;
  }
}

function confirmBind(row: AiKnowledgeChunkPipeline) {
  Modal.confirm({
    content: t('pages.ai.knowledge.pipelineBindConfirm', {
      count: props.knowledge.documentCount,
      name: row.name,
    }),
    okText: t('pages.common.confirm'),
    title: t('pages.ai.knowledge.pipelineBindTitle'),
    onOk: () => bind(row),
  });
}

function confirmUnbind() {
  Modal.confirm({
    content: t('pages.ai.knowledge.pipelineUnbindConfirm', {
      count: props.knowledge.documentCount,
      name: props.knowledge.activePipelineName ?? '',
    }),
    okText: t('pages.common.confirm'),
    title: t('pages.ai.knowledge.pipelineUnbindTitle'),
    onOk: () => unbind(),
  });
}

/** 删除未绑定版本：生效中的版本前端隐藏入口，服务端再兜底拒绝 */
async function remove(row: AiKnowledgeChunkPipeline) {
  busyId.value = String(row.id);
  try {
    await aiKnowledgeDeletePipeline(props.knowledge.id, row.id);
    message.success(t('pages.ai.knowledge.pipelineDeleted'));
    emit('changed');
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.pipelineDeleteFailed'),
    );
  } finally {
    busyId.value = null;
  }
}

function confirmRemove(row: AiKnowledgeChunkPipeline) {
  Modal.confirm({
    content: t('pages.ai.knowledge.pipelineDeleteConfirm', {
      name: row.name,
      version: row.pipelineVersion,
    }),
    okButtonProps: { danger: true },
    okText: t('pages.common.delete'),
    title: t('pages.ai.knowledge.pipelineDeleteTitle'),
    onOk: () => remove(row),
  });
}

/** 详情抽屉「复制为新版本」：关闭抽屉后以旧版本为底稿打开新建弹窗 */
function handleCopyFromDrawer(row: AiKnowledgeChunkPipeline) {
  pipelineDetailApi.close();
  chunkPipelineModalApi
    .setData({ knowledgeId: props.knowledge.id, source: row })
    .open();
}

/** 触发绑定/解绑统一入口：模板按钮按当前态分发 */
function handleAction(row: AiKnowledgeChunkPipeline) {
  if (String(row.id) === activeId.value) {
    confirmUnbind();
    return;
  }
  confirmBind(row);
}
</script>

<template>
  <Spin :spinning="loading" class="pipeline-spin">
    <div class="flex h-full min-h-0 flex-col gap-3">
      <div class="flex flex-wrap items-start gap-x-4 gap-y-2 border-b pb-3">
        <div class="min-w-0">
          <div class="text-sm font-medium">
            {{ $t('pages.ai.knowledge.pipelinePanelTitle') }}
          </div>
          <div class="text-muted-foreground mt-0.5 text-xs">
            {{ $t('pages.ai.knowledge.pipelinePanelHint') }}
          </div>
        </div>
        <div class="ml-auto flex items-center gap-2">
          <Tag v-if="activeId" color="green">
            {{ effectiveText }}
          </Tag>
          <Tag v-else>{{ effectiveText }}</Tag>
          <Button
            :icon="h(ReloadOutlined)"
            size="small"
            @click="() => void load()"
          >
            {{ $t('pages.ai.knowledge.pipelineReload') }}
          </Button>
          <Button
            v-if="canManage"
            :icon="h(PlusOutlined)"
            size="small"
            type="primary"
            @click="
              chunkPipelineModalApi
                .setData({ knowledgeId: knowledge.id })
                .open()
            "
          >
            {{ $t('pages.ai.knowledge.pipelineCreateAction') }}
          </Button>
        </div>
      </div>

      <Alert v-if="error" :message="error" show-icon type="error" />
      <Alert
        v-else-if="activeId"
        :message="$t('pages.ai.knowledge.pipelineActiveAlert')"
        show-icon
        type="info"
      />

      <div
        v-if="rows.length === 0 && !error"
        class="flex flex-1 items-center justify-center"
      >
        <Empty :description="$t('pages.ai.knowledge.pipelineEmpty')" />
      </div>
      <DataTable
        v-else-if="rows.length > 0"
        :columns="columns"
        :data-source="rows"
        :pagination="false"
        :row-key="(row: AiKnowledgeChunkPipeline) => row.id"
        size="small"
      >
        <template #bodyCell="{ column, record, text }">
          <template v-if="column.key === 'kind'">
            <Tag :color="record.kind === 'dsl' ? 'purple' : 'blue'">
              {{ pipelineKindLabel(record.kind) }}
            </Tag>
          </template>
          <template v-else-if="column.key === 'pipelineVersion'">
            v{{ record.pipelineVersion }}
          </template>
          <template v-else-if="column.key === 'description'">
            <Tooltip :title="describePipeline(record)">
              {{ describePipeline(record) }}
            </Tooltip>
          </template>
          <template v-else-if="column.key === 'hash'">
            <Tooltip :title="record.pipelineHash">
              {{ shortPipelineHash(record.pipelineHash) }}
            </Tooltip>
          </template>
          <template v-else-if="column.key === 'action'">
            <Button
              size="small"
              type="link"
              @click="
                pipelineDetailApi.setData({ pipeline: record }).open()
              "
            >
              {{ $t('pages.ai.knowledge.pipelineDetailAction') }}
            </Button>
            <Button
              v-if="canManage"
              :loading="busyId === String(record.id)"
              size="small"
              :type="String(record.id) === activeId ? 'default' : 'link'"
              @click="handleAction(record)"
            >
              {{
                String(record.id) === activeId
                  ? $t('pages.ai.knowledge.pipelineUnbind')
                  : $t('pages.ai.knowledge.pipelineBind')
              }}
            </Button>
            <Button
              v-if="canManage && String(record.id) !== activeId"
              :loading="busyId === String(record.id)"
              danger
              size="small"
              type="link"
              @click="confirmRemove(record)"
            >
              {{ $t('pages.ai.knowledge.pipelineDelete') }}
            </Button>
          </template>
          <template v-else>{{ text }}</template>
        </template>
      </DataTable>

      <PipelineDetailDrawer @copy="handleCopyFromDrawer" />
      <ChunkPipelineModal @created="emit('changed')" />
    </div>
  </Spin>
</template>

<style scoped>
/*
 * 外层 Spin 的 nested-loading 包装默认不承载高度，会截断 Tabs→面板的高度链，
 * 导致面板与表格缩到内容高度；补齐两层让面板吃满页签内容区，
 * DataTable(autoHeight) 的表体才能按剩余高度自适应。
 */
.pipeline-spin {
  height: 100%;
}

.pipeline-spin :deep(.ant-spin-container) {
  height: 100%;
}
</style>
