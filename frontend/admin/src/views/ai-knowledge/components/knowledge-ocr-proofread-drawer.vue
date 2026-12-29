<script setup lang="ts">
import type {
  AiKnowledgeProofreadItem,
  AiKnowledgeProofreadWorkspace,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import type {
  ProofreadDraftLine,
  ProofreadEditorAction,
  ProofreadEditorState,
} from './proofread-editor-model';

import { computed, nextTick, onBeforeUnmount, ref, toRef, watch } from 'vue';

import {
  aiKnowledgeProofreadDiscardDraft,
  aiKnowledgeProofreadMarkReviewed,
  aiKnowledgeProofreadPublish,
  aiKnowledgeProofreadRestoreMachine,
  aiKnowledgeProofreadStatus,
  aiKnowledgeProofreadWorkspace,
} from '@/api/ai/knowledge';
import {
  CheckCircleFilled,
  CheckOutlined,
  CloudUploadOutlined,
  DeleteOutlined,
  DragOutlined,
  ExpandOutlined,
  ReloadOutlined,
  RollbackOutlined,
  SaveOutlined,
  UndoOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Drawer,
  message,
  Modal,
  Segmented,
  Spin,
  Tag,
} from 'antdv-next';

import {
  autoMergeParagraphs,
  createPageState,
  reduceProofreadEditor,
} from './proofread-editor-model';
import ProofreadLineList from './proofread-line-list.vue';
import ProofreadPageCanvas from './proofread-page-canvas.vue';
import ProofreadPager from './proofread-pager.vue';
import {
  isProofreadVersionConflict,
  useProofreadDraftSync,
} from './use-proofread-draft-sync';

const props = defineProps<{
  documentId: ID;
  fileName?: string;
  initialPage?: number;
  knowledgeId: ID;
  open: boolean;
}>();

const emit = defineEmits<{ changed: []; 'update:open': [value: boolean] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const workspace = ref<AiKnowledgeProofreadWorkspace | null>(null);
const page = ref(1);
const imageUrl = ref<null | string>(null);
const loading = ref(false);
const loadError = ref('');
const drawMode = ref(false);
const selectedKey = ref<null | string>(null);
const zoom = ref(1);
const fitWidth = ref(false);
const paneRef = ref<HTMLElement | null>(null);
const paneWidth = ref(0);
const reviewedPages = ref(new Set<number>());
const lastSavedAt = ref<Date | null>(null);
const saveError = ref('');
const conflictOpen = ref(false);
const publishing = ref(false);

const states = ref(new Map<number, ProofreadEditorState>());
const undoMergeStates = ref(new Map<number, ProofreadEditorState>());
const baselines = ref(new Map<number, AiKnowledgeProofreadItem[]>());
const originals = ref(new Map<string, string>());

const version = ref(0);
const setVersion = (value: number) => {
  version.value = value;
};
const sync = useProofreadDraftSync({
  documentId: toRef(() => props.documentId),
  getVersion: () => version.value,
  knowledgeId: toRef(() => props.knowledgeId),
  onSaved: () => {
    lastSavedAt.value = new Date();
    saveError.value = '';
  },
  onSaveFailed: (error) => {
    const text = error instanceof Error ? error.message : String(error);
    saveError.value = text;
    if (isProofreadVersionConflict(error)) {
      conflictOpen.value = true;
    }
  },
  setVersion,
});

const currentItems = computed<ProofreadDraftLine[]>(
  () => states.value.get(page.value)?.items ?? [],
);
const modifiedCount = computed(
  () =>
    currentItems.value.filter(
      (item) => item.modified || item.origin === 'manual',
    ).length,
);
const statusTag = computed(() => {
  const target = workspace.value;
  if (!target) {
    return null;
  }
  if (target.proofreadSyncStatus === 'failed') {
    return { color: 'red', key: 'pages.ai.knowledge.proofread.syncFailed' };
  }
  if (
    target.hasActiveProofread ||
    target.proofreadSyncStatus === 'pending' ||
    target.proofreadSyncStatus === 'processing' ||
    target.proofreadSyncStatus === 'syncing'
  ) {
    return { color: 'blue', key: 'pages.ai.knowledge.proofread.syncPending' };
  }
  if (target.proofreadStatus === 'active') {
    return {
      color: 'green',
      key: 'pages.ai.knowledge.proofread.activeApplied',
    };
  }
  if (target.proofreadStatus === 'draft') {
    return {
      color: 'orange',
      key: 'pages.ai.knowledge.proofread.draftUnpublished',
    };
  }
  return null;
});

/** 适应宽度：按左栏可视宽折算缩放，使页图恰好铺满而不出现横向滚动 */
const fitZoom = computed(() => {
  const pageWidth = workspace.value?.pageWidth ?? 595;
  if (!paneWidth.value) {
    return 1;
  }
  return Math.min(1.5, Math.max(0.2, (paneWidth.value - 24) / pageWidth));
});
const canvasZoom = computed(() =>
  fitWidth.value ? fitZoom.value : zoom.value,
);
/** 当前页是否已标记核对：右栏标题行的状态开关 */
const pageReviewed = computed(() => reviewedPages.value.has(page.value));
const canUndoMerge = computed(() => undoMergeStates.value.has(page.value));

function clearUndo(pageNumber: number) {
  if (!undoMergeStates.value.has(pageNumber)) {
    return;
  }
  const next = new Map(undoMergeStates.value);
  next.delete(pageNumber);
  undoMergeStates.value = next;
}

function remember(pageNumber: number, items: AiKnowledgeProofreadItem[]) {
  baselines.value.set(
    pageNumber,
    items.map((item) => ({ ...item })),
  );
  const state = createPageState(items);
  states.value.set(pageNumber, state);
  originals.value = new Map([
    ...originals.value,
    ...state.items.map((line) => [line.clientKey, line.text] as const),
  ]);
  sync.rememberPage(pageNumber, state, items);
}

function applyAction(action: ProofreadEditorAction) {
  const state = states.value.get(page.value);
  if (!state) {
    return;
  }
  // 任意手动编辑都会改变状态快照，撤销目标随之失效，避免回滚丢失后续改动
  clearUndo(page.value);
  const next = reduceProofreadEditor(state, action);
  states.value = new Map(states.value).set(page.value, next);
  sync.rememberPage(page.value, next, baselines.value.get(page.value) ?? []);
  sync.markDirty(page.value);
}

/** 一键智能合并当前页折行；合并前保存该页快照供撤销 */
function autoMergePage() {
  const state = states.value.get(page.value);
  if (!state || loading.value) {
    return;
  }
  const result = autoMergeParagraphs(state);
  if (result.mergedCount === 0) {
    message.info(t('pages.ai.knowledge.proofread.autoMergeNone'));
    return;
  }
  undoMergeStates.value = new Map(undoMergeStates.value).set(page.value, state);
  states.value = new Map(states.value).set(page.value, result.state);
  sync.rememberPage(
    page.value,
    result.state,
    baselines.value.get(page.value) ?? [],
  );
  sync.markDirty(page.value);
  selectedKey.value = null;
  message.success(
    t('pages.ai.knowledge.proofread.autoMergeDone', {
      count: result.mergedCount,
    }),
  );
}

/** 撤销本页最近一次智能合并，恢复合并前状态并继续走自动保存 */
function undoAutoMerge() {
  const snapshot = undoMergeStates.value.get(page.value);
  if (!snapshot) {
    return;
  }
  clearUndo(page.value);
  states.value = new Map(states.value).set(page.value, snapshot);
  sync.rememberPage(
    page.value,
    snapshot,
    baselines.value.get(page.value) ?? [],
  );
  sync.markDirty(page.value);
  selectedKey.value = null;
  message.success(t('pages.ai.knowledge.proofread.undoMergeDone'));
}

async function loadWorkspace(targetPage?: number) {
  loading.value = true;
  loadError.value = '';
  try {
    const result = await aiKnowledgeProofreadWorkspace(
      props.knowledgeId,
      props.documentId,
      targetPage ?? props.initialPage,
    );
    workspace.value = result.workspace;
    page.value = result.workspace.currentPage;
    setVersion(result.workspace.version);
    reviewedPages.value = new Set(result.workspace.reviewedPages ?? []);
    if (!states.value.has(page.value)) {
      remember(page.value, result.workspace.items);
    }
    if (result.image) {
      revokeImage();
      imageUrl.value = URL.createObjectURL(result.image);
    }
  } catch (caught) {
    loadError.value =
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.proofread.loadFailed');
  } finally {
    loading.value = false;
  }
}

async function loadStatus() {
  if (!props.open || document.hidden || !workspace.value) {
    return null;
  }
  try {
    const status = await aiKnowledgeProofreadStatus(
      props.knowledgeId,
      props.documentId,
    );
    workspace.value = { ...workspace.value, ...status };
    return status;
  } catch {
    // 状态轮询失败不打断编辑，退避后重试
    return null;
  }
}

/** 轮询节奏：同步中 3s 紧跟；失败退避 15s； idle/failed 60s 一次心跳 */
function scheduleStatusRefresh(delay: number) {
  if (statusTimer) {
    clearTimeout(statusTimer);
  }
  statusTimer = setTimeout(() => {
    statusTimer = null;
    void runStatusTick();
  }, delay);
}

async function runStatusTick() {
  if (!props.open || document.hidden || !workspace.value) {
    return;
  }
  const status = await loadStatus();
  if (status === null) {
    scheduleStatusRefresh(15_000);
    return;
  }
  const syncing =
    status.proofreadSyncStatus === 'pending' ||
    status.proofreadSyncStatus === 'processing' ||
    status.proofreadSyncStatus === 'syncing';
  scheduleStatusRefresh(syncing ? 3_000 : 60_000);
}

let statusTimer: null | ReturnType<typeof setTimeout> = null;
watch(
  () => props.open,
  (open) => {
    if (!open) {
      revokeImage();
      if (statusTimer) {
        clearTimeout(statusTimer);
        statusTimer = null;
      }
      return;
    }
    void loadWorkspace();
    scheduleStatusRefresh(3_000);
    void observePane();
  },
  { immediate: true },
);

let paneObserver: null | ResizeObserver = null;
/** 左栏宽度驱动「适应宽度」缩放；抽屉关闭期间元素不挂载，重新打开时重绑 */
async function observePane() {
  await nextTick();
  const el = paneRef.value;
  if (!el || paneObserver || typeof ResizeObserver === 'undefined') {
    return;
  }
  paneObserver = new ResizeObserver((entries) => {
    paneWidth.value = entries[0]?.contentRect.width ?? 0;
  });
  paneObserver.observe(el);
}

function revokeImage() {
  if (imageUrl.value) {
    URL.revokeObjectURL(imageUrl.value);
    imageUrl.value = null;
  }
}

async function changePage(next: number) {
  if (next === page.value || loading.value) {
    return;
  }
  await sync.flush();
  selectedKey.value = null;
  await loadWorkspace(next);
}

async function saveDraft() {
  saveError.value = '';
  await sync.flush();
  if (saveError.value) {
    return;
  }
  message.success(t('pages.ai.knowledge.proofread.saved'));
}

/** 关闭前脏页兜底：先落盘再关；确认框取消则保持抽屉打开 */
function handleClose() {
  if (sync.dirtyPages().length === 0) {
    emit('update:open', false);
    return;
  }
  Modal.confirm({
    title: t('pages.ai.knowledge.proofread.closeDirtyTitle'),
    content: t('pages.ai.knowledge.proofread.closeDirtyTip'),
    onOk: async () => {
      await sync.flush();
      // 落盘失败（含版本冲突）时保持抽屉打开，避免改动随关闭丢失
      if (saveError.value) {
        return;
      }
      emit('update:open', false);
    },
  });
}

async function toggleReviewed(reviewed: boolean) {
  const target = page.value;
  try {
    const result = await aiKnowledgeProofreadMarkReviewed(
      props.knowledgeId,
      props.documentId,
      target,
      reviewed,
      version.value,
    );
    const next = new Set(reviewedPages.value);
    if (reviewed) {
      next.add(target);
    } else {
      next.delete(target);
    }
    reviewedPages.value = next;
    setVersion(result.version);
  } catch (caught) {
    const text = caught instanceof Error ? caught.message : String(caught);
    if (isProofreadVersionConflict(caught)) {
      conflictOpen.value = true;
    }
    message.error(text);
  }
}

async function publish() {
  saveError.value = '';
  publishing.value = true;
  try {
    await sync.flush();
    const result = await aiKnowledgeProofreadPublish(
      props.knowledgeId,
      props.documentId,
      version.value,
    );
    if (workspace.value) {
      workspace.value = { ...workspace.value, ...result };
    }
    // 发布不返回新版本号：版本已在保存链路更新，直接沿用当前值
    setVersion(version.value);
    scheduleStatusRefresh(3_000);
    message.success(t('pages.ai.knowledge.proofread.published'));
    emit('changed');
  } catch (caught) {
    const text = caught instanceof Error ? caught.message : String(caught);
    if (isProofreadVersionConflict(caught)) {
      conflictOpen.value = true;
    }
    message.error(text);
  } finally {
    publishing.value = false;
  }
}

async function discardDraft() {
  Modal.confirm({
    title: t('pages.ai.knowledge.proofread.discardConfirm'),
    onOk: async () => {
      const result = await aiKnowledgeProofreadDiscardDraft(
        props.knowledgeId,
        props.documentId,
        version.value,
      );
      setVersion(result?.version ?? version.value);
      states.value.delete(page.value);
      clearUndo(page.value);
      await loadWorkspace(page.value);
      scheduleStatusRefresh(3_000);
      emit('changed');
    },
  });
}

function restoreMachine() {
  Modal.confirm({
    okType: 'danger',
    title: t('pages.ai.knowledge.proofread.restoreConfirm'),
    onOk: async () => {
      const result = await aiKnowledgeProofreadRestoreMachine(
        props.knowledgeId,
        props.documentId,
        version.value,
      );
      workspace.value = workspace.value
        ? { ...workspace.value, ...result }
        : workspace.value;
      states.value.delete(page.value);
      clearUndo(page.value);
      await loadWorkspace(page.value);
      scheduleStatusRefresh(3_000);
      emit('changed');
    },
  });
}

function resetPage() {
  const baseline = baselines.value.get(page.value);
  if (baseline) {
    applyAction({ baseline, type: 'reset' });
  }
}

function resolveConflict(reload: boolean) {
  conflictOpen.value = false;
  if (reload) {
    states.value.delete(page.value);
    clearUndo(page.value);
    originals.value = new Map();
    void loadWorkspace(page.value);
  }
}

onBeforeUnmount(() => {
  revokeImage();
  if (statusTimer) {
    clearTimeout(statusTimer);
  }
  paneObserver?.disconnect();
  sync.clear();
});
</script>

<template>
  <Drawer
    :open="open"
    :size="1440"
    :title="t('pages.ai.knowledge.proofread.title', { name: fileName ?? '' })"
    @close="handleClose"
  >
    <div class="flex h-full min-h-0 flex-col gap-2">
      <div class="flex shrink-0 flex-wrap items-center gap-2">
        <Tag v-if="statusTag" :color="statusTag.color">
          {{ t(statusTag.key) }}
        </Tag>
        <span class="text-xs text-slate-500">
          {{ t('pages.ai.knowledge.proofread.version', { version }) }}
        </span>
        <Segmented
          :model-value="fitWidth ? 'fit' : String(zoom)"
          :options="[
            { label: '50%', value: '0.5' },
            { label: '75%', value: '0.75' },
            { label: '100%', value: '1' },
            { label: '150%', value: '1.5' },
          ]"
          @change="
            (value: string) => {
              fitWidth = false;
              zoom = Number(value);
            }
          "
        />
        <Button
          size="small"
          :type="fitWidth ? 'primary' : 'default'"
          @click="fitWidth = !fitWidth"
        >
          <template #icon><ExpandOutlined /></template>
          {{ t('pages.ai.knowledge.proofread.fitWidth') }}
        </Button>
        <Button
          size="small"
          :type="drawMode ? 'primary' : 'default'"
          @click="drawMode = !drawMode"
        >
          <template #icon><DragOutlined /></template>
          {{ t('pages.ai.knowledge.proofread.drawBox') }}
        </Button>
        <Button
          size="small"
          :disabled="loading || currentItems.length < 2"
          @click="autoMergePage"
        >
          {{ t('pages.ai.knowledge.proofread.autoMerge') }}
        </Button>
        <Button v-if="canUndoMerge" size="small" @click="undoAutoMerge">
          <template #icon><UndoOutlined /></template>
          {{ t('pages.ai.knowledge.proofread.undoAutoMerge') }}
        </Button>

        <ProofreadPager
          :page="page"
          :page-count="workspace?.pageCount ?? 1"
          :low-confidence-pages="workspace?.lowConfidencePages ?? []"
          :modified-pages="workspace?.modifiedPages ?? []"
          :reviewed-pages="[...reviewedPages]"
          :disabled="loading"
          @change="changePage"
        />
      </div>

      <Alert
        v-if="loadError"
        type="error"
        show-icon
        :message="loadError"
        class="shrink-0"
      />

      <Spin
        :spinning="loading"
        :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
        class="min-h-0 flex-1"
      >
        <div class="flex h-full min-h-0 gap-3">
          <div
            ref="paneRef"
            class="min-w-0 flex-1 overflow-auto rounded border border-slate-200"
          >
            <ProofreadPageCanvas
              :draw-mode="drawMode"
              :image-url="imageUrl"
              :items="currentItems"
              :low-confidence-threshold="
                workspace?.lowConfidenceThreshold ?? 0.6
              "
              :page-height="workspace?.pageHeight ?? 842"
              :page-width="workspace?.pageWidth ?? 595"
              :selected-key="selectedKey"
              :zoom="canvasZoom"
              @draw-box="
                (box) => {
                  applyAction({ box, type: 'drawInsert' });
                  drawMode = false;
                }
              "
              @move-box="
                (box, key) => applyAction({ box, key, type: 'moveBox' })
              "
              @select="(key) => (selectedKey = key)"
            />
          </div>
          <div
            class="flex min-h-0 flex-1 flex-col overflow-hidden rounded border border-slate-200"
          >
            <ProofreadLineList
              :items="currentItems"
              :low-confidence-threshold="
                workspace?.lowConfidenceThreshold ?? 0.6
              "
              :original-text-of="(key) => originals.get(key) ?? ''"
              :saving="sync.saving.value"
              :selected-key="selectedKey"
              @convert-table="
                (groupKey) =>
                  applyAction({
                    groupKey,
                    pageHeight: workspace?.pageHeight ?? 842,
                    type: 'convertTable',
                  })
              "
              @insert-below="(key) => applyAction({ key, type: 'insertBelow' })"
              @merge-next="(key) => applyAction({ key, type: 'mergeNext' })"
              @move="(delta, key) => applyAction({ delta, key, type: 'move' })"
              @paste="(text) => applyAction({ text, type: 'pastePage' })"
              @remove="(key) => applyAction({ key, type: 'remove' })"
              @select="(key) => (selectedKey = key)"
              @update-text="
                (key, text) => applyAction({ key, text, type: 'edit' })
              "
            >
              <template #headerActions>
                <Button
                  size="small"
                  :type="pageReviewed ? 'primary' : 'default'"
                  :disabled="loading"
                  @click="toggleReviewed(!pageReviewed)"
                >
                  <template #icon>
                    <CheckCircleFilled v-if="pageReviewed" />
                    <CheckOutlined v-else />
                  </template>
                  {{
                    pageReviewed
                      ? t('pages.ai.knowledge.proofread.reviewed')
                      : t('pages.ai.knowledge.proofread.markReviewed')
                  }}
                </Button>
              </template>
            </ProofreadLineList>
          </div>
        </div>
      </Spin>

      <div
        class="flex shrink-0 flex-wrap items-center justify-between gap-2 border-t border-slate-200 pt-2"
      >
        <div class="text-xs text-slate-500">
          <span v-if="saveError" class="text-red-500">{{ saveError }}</span>
          <span v-else-if="lastSavedAt">
            {{
              t('pages.ai.knowledge.proofread.savedAt', {
                time: lastSavedAt.toLocaleTimeString(),
              })
            }}
          </span>
          <span v-else>{{
            t('pages.ai.knowledge.proofread.autosaveHint')
          }}</span>
          ·
          {{
            t('pages.ai.knowledge.proofread.changedLines', {
              count: modifiedCount,
            })
          }}
        </div>
        <div class="flex flex-wrap gap-2">
          <Button size="small" @click="restoreMachine">
            <template #icon><RollbackOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.restoreMachine') }}
          </Button>
          <Button size="small" @click="resetPage">
            <template #icon><ReloadOutlined /></template>
            {{ t('pages.common.reset') }}
          </Button>
          <Button size="small" danger @click="discardDraft">
            <template #icon><DeleteOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.discardDraft') }}
          </Button>
          <Button size="small" :loading="sync.saving.value" @click="saveDraft">
            <template #icon><SaveOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.saveDraft') }}
          </Button>
          <Button
            size="small"
            type="primary"
            :disabled="workspace?.hasActiveProofread || publishing"
            :loading="publishing"
            @click="publish"
          >
            <template #icon><CloudUploadOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.publish') }}
          </Button>
        </div>
      </div>
    </div>

    <Modal
      v-model:open="conflictOpen"
      :title="t('pages.ai.knowledge.proofread.conflictTitle')"
      @ok="resolveConflict(true)"
    >
      {{ t('pages.ai.knowledge.proofread.conflictTip') }}
      <template #cancelText>
        {{ t('pages.ai.knowledge.proofread.keepEditing') }}
      </template>
    </Modal>
  </Drawer>
</template>
