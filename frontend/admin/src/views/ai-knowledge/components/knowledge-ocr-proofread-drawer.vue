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
  MergeCellsOutlined,
  ReloadOutlined,
  RollbackOutlined,
  SaveOutlined,
  UndoOutlined,
} from '@antdv-next/icons';
import { useMudI18n } from '@mud/ui/locales';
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

const { t } = useMudI18n();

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
const reviewing = ref(false);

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

/** 工作区请求令牌：翻页/重载/关闭时丢弃过期响应，避免旧结果覆盖新页或关闭后仍赋值 */
let workspaceToken = 0;

async function loadWorkspace(targetPage?: number) {
  const token = ++workspaceToken;
  loading.value = true;
  loadError.value = '';
  try {
    const result = await aiKnowledgeProofreadWorkspace(
      props.knowledgeId,
      props.documentId,
      targetPage ?? props.initialPage,
    );
    if (token !== workspaceToken || !props.open) {
      return;
    }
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
    if (token !== workspaceToken || !props.open) {
      return;
    }
    loadError.value =
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.proofread.loadFailed');
  } finally {
    if (token === workspaceToken) {
      loading.value = false;
    }
  }
}

async function loadStatus() {
  if (!props.open || document.hidden || !workspace.value) {
    return null;
  }
  const targetDocumentId = props.documentId;
  try {
    const status = await aiKnowledgeProofreadStatus(
      props.knowledgeId,
      targetDocumentId,
    );
    // 请求期间抽屉已关闭或切换了文档：丢弃过期状态，避免污染当前工作区
    if (!props.open || props.documentId !== targetDocumentId) {
      return null;
    }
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
  if (!props.open || !workspace.value) {
    return;
  }
  if (document.hidden) {
    // 标签页隐藏时暂停请求但保持计时器存活，回到页面后能自动恢复轮询
    scheduleStatusRefresh(15_000);
    return;
  }
  const status = await loadStatus();
  // 请求期间抽屉已关闭：不再续期计时器，避免关闭后仍在轮询
  if (!props.open) {
    return;
  }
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
      workspaceToken += 1;
      loading.value = false;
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
  // 有页落盘失败时留在当前页，避免用户带着未保存改动离开
  if (sync.dirtyPages().length > 0 || saveError.value) {
    return;
  }
  selectedKey.value = null;
  await loadWorkspace(next);
}

async function saveDraft() {
  saveError.value = '';
  await sync.flush();
  if (sync.dirtyPages().length > 0 || saveError.value) {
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
      if (sync.dirtyPages().length > 0 || saveError.value) {
        return;
      }
      emit('update:open', false);
    },
  });
}

async function toggleReviewed(reviewed: boolean) {
  if (reviewing.value) {
    return;
  }
  const target = page.value;
  reviewing.value = true;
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
  } finally {
    reviewing.value = false;
  }
}

async function publish() {
  saveError.value = '';
  publishing.value = true;
  try {
    await sync.flush();
    // 脏页落盘失败时中止发布：否则会把未保存的编辑发布出去
    if (sync.dirtyPages().length > 0 || saveError.value) {
      return;
    }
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
      try {
        const result = await aiKnowledgeProofreadDiscardDraft(
          props.knowledgeId,
          props.documentId,
          version.value,
        );
        setVersion(result?.version ?? version.value);
        sync.forgetPage(page.value);
        saveError.value = '';
        states.value.delete(page.value);
        clearUndo(page.value);
        await loadWorkspace(page.value);
        scheduleStatusRefresh(3_000);
        emit('changed');
      } catch (caught) {
        const text = caught instanceof Error ? caught.message : String(caught);
        if (isProofreadVersionConflict(caught)) {
          conflictOpen.value = true;
        }
        message.error(text);
        throw caught;
      }
    },
  });
}

function restoreMachine() {
  Modal.confirm({
    okType: 'danger',
    title: t('pages.ai.knowledge.proofread.restoreConfirm'),
    onOk: async () => {
      try {
        const result = await aiKnowledgeProofreadRestoreMachine(
          props.knowledgeId,
          props.documentId,
          version.value,
        );
        workspace.value = workspace.value
          ? { ...workspace.value, ...result }
          : workspace.value;
        sync.forgetPage(page.value);
        saveError.value = '';
        states.value.delete(page.value);
        clearUndo(page.value);
        await loadWorkspace(page.value);
        scheduleStatusRefresh(3_000);
        emit('changed');
      } catch (caught) {
        const text = caught instanceof Error ? caught.message : String(caught);
        if (isProofreadVersionConflict(caught)) {
          conflictOpen.value = true;
        }
        message.error(text);
        throw caught;
      }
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
    // 丢弃冲突页的本地草稿与待保存任务，避免重载后旧内容再次覆盖服务端
    sync.forgetPage(page.value);
    saveError.value = '';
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
      <div class="proofread-topbar flex shrink-0 flex-wrap items-center gap-2">
        <Tag
          v-if="statusTag"
          :color="statusTag.color"
          class="proofread-status-tag"
        >
          {{ t(statusTag.key) }}
        </Tag>
        <span class="proofread-version-chip">
          {{ t('pages.ai.knowledge.proofread.version', { version }) }}
        </span>
        <Segmented
          class="proofread-zoom-segmented"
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
        <div class="proofread-tool-group">
          <Button
            size="small"
            class="proofread-tool-btn"
            :class="{ 'is-active': fitWidth }"
            :type="fitWidth ? 'primary' : 'default'"
            @click="fitWidth = !fitWidth"
          >
            <template #icon><ExpandOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.fitWidth') }}
          </Button>
          <Button
            size="small"
            class="proofread-tool-btn"
            :class="{ 'is-active': drawMode }"
            :type="drawMode ? 'primary' : 'default'"
            @click="drawMode = !drawMode"
          >
            <template #icon><DragOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.drawBox') }}
          </Button>
          <Button
            size="small"
            class="proofread-merge-btn"
            :disabled="loading || currentItems.length < 2"
            @click="autoMergePage"
          >
            <template #icon><MergeCellsOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.autoMerge') }}
          </Button>
        </div>
        <Button
          v-if="canUndoMerge"
          size="small"
          class="proofread-undo-btn"
          @click="undoAutoMerge"
        >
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
            class="proofread-pane min-w-0 flex-1 overflow-auto"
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
            class="proofread-list-pane flex min-h-0 flex-1 flex-col overflow-hidden"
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
                  class="proofread-review-btn"
                  :class="{ 'is-reviewed': pageReviewed }"
                  :type="pageReviewed ? 'primary' : 'default'"
                  :disabled="loading || reviewing"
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
        class="proofread-footer flex shrink-0 flex-wrap items-center justify-between gap-2"
      >
        <div
          class="proofread-save-state"
          :class="saveError ? 'is-error' : lastSavedAt ? 'is-saved' : ''"
        >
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
        <div class="flex flex-wrap items-center gap-2">
          <Button
            size="small"
            class="proofread-footer-btn"
            @click="restoreMachine"
          >
            <template #icon><RollbackOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.restoreMachine') }}
          </Button>
          <Button size="small" class="proofread-footer-btn" @click="resetPage">
            <template #icon><ReloadOutlined /></template>
            {{ t('pages.common.reset') }}
          </Button>
          <Button
            size="small"
            danger
            class="proofread-footer-btn is-danger"
            @click="discardDraft"
          >
            <template #icon><DeleteOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.discardDraft') }}
          </Button>
          <Button
            size="small"
            class="proofread-footer-btn is-save"
            :loading="sync.saving.value"
            @click="saveDraft"
          >
            <template #icon><SaveOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.saveDraft') }}
          </Button>
          <Button
            size="small"
            type="primary"
            class="proofread-footer-btn is-publish"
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

<style scoped>
.proofread-tool-group {
  display: inline-flex;
  gap: 2px;
  align-items: center;
  padding: 3px;
  background: var(--ant-color-fill-quaternary);
  border: 1px solid var(--ant-color-border);
  border-radius: 10px;
  box-shadow: inset 0 1px 2px rgb(0 0 0 / 6%);
}

.proofread-tool-btn.ant-btn,
.proofread-merge-btn.ant-btn,
.proofread-undo-btn.ant-btn {
  height: 26px;
  padding: 0 10px;
  font-size: 12px;
  font-weight: 500;
  border-radius: 7px;
  box-shadow: none;
  transition: all 0.18s ease;
}

.proofread-tool-btn.ant-btn {
  color: var(--ant-color-text-secondary);
  background: transparent;
  border-color: transparent;
}

.proofread-tool-btn.ant-btn:hover {
  color: var(--ant-color-primary);
  background: var(--ant-color-bg-container);
  border-color: transparent;
  box-shadow: 0 1px 4px rgb(0 0 0 / 12%);
}

.proofread-tool-btn.is-active.ant-btn,
.proofread-tool-btn.is-active.ant-btn:hover {
  color: #fff;
  background: var(--ant-color-primary);
  border-color: transparent;
  box-shadow: 0 2px 8px rgb(0 0 0 / 20%);
}

.proofread-merge-btn.ant-btn {
  color: var(--ant-color-primary);
  background: var(--ant-color-primary-bg);
  border-color: var(--ant-color-primary-border);
}

.proofread-merge-btn.ant-btn:hover:not(:disabled) {
  color: var(--ant-color-primary-active);
  background: var(--ant-color-primary-bg-hover);
  border-color: var(--ant-color-primary-border-hover);
  box-shadow: 0 2px 8px rgb(0 0 0 / 15%);
}

.proofread-merge-btn.ant-btn:disabled {
  color: var(--ant-color-text-quaternary);
  background: var(--ant-color-fill-quaternary);
  border-color: var(--ant-color-border);
}

.proofread-undo-btn.ant-btn {
  color: var(--ant-color-warning-active);
  background: var(--ant-color-warning-bg);
  border-color: var(--ant-color-warning-border);
}

.proofread-undo-btn.ant-btn:hover:not(:disabled) {
  color: var(--ant-color-warning-active);
  background: var(--ant-color-warning-bg-hover);
  border-color: var(--ant-color-warning-border-hover);
  box-shadow: 0 2px 8px rgb(0 0 0 / 15%);
}

.proofread-footer-btn.ant-btn {
  height: 32px;
  padding: 0 14px;
  font-size: 13px;
  font-weight: 500;
  border-radius: 8px;
  box-shadow: 0 1px 2px rgb(0 0 0 / 6%);
  transition: all 0.18s ease;
}

.proofread-footer-btn.ant-btn:not(.is-save, .is-publish, .is-danger):hover:not(
    :disabled
  ) {
  color: var(--ant-color-text);
  background: var(--ant-color-fill-quaternary);
  border-color: var(--ant-color-border);
  box-shadow: 0 2px 6px rgb(0 0 0 / 12%);
  transform: translateY(-1px);
}

.proofread-footer-btn.is-danger.ant-btn {
  color: var(--ant-color-error);
  background: var(--ant-color-error-bg);
  border-color: var(--ant-color-error-border);
}

.proofread-footer-btn.is-danger.ant-btn:hover:not(:disabled) {
  color: var(--ant-color-error-active);
  background: var(--ant-color-error-bg-hover);
  border-color: var(--ant-color-error-border-hover);
  box-shadow: 0 2px 8px rgb(0 0 0 / 18%);
  transform: translateY(-1px);
}

.proofread-footer-btn.is-save.ant-btn {
  color: var(--ant-color-primary-active);
  background: var(--ant-color-primary-bg);
  border-color: var(--ant-color-primary-border);
}

.proofread-footer-btn.is-save.ant-btn:hover:not(:disabled) {
  color: var(--ant-color-primary-active);
  background: var(--ant-color-primary-bg-hover);
  border-color: var(--ant-color-primary-border-hover);
  box-shadow: 0 2px 8px rgb(0 0 0 / 15%);
  transform: translateY(-1px);
}

.proofread-footer-btn.is-publish.ant-btn {
  color: #fff;
  background: linear-gradient(
    135deg,
    var(--ant-color-primary) 0%,
    var(--ant-color-primary-active) 100%
  );
  border-color: transparent;
  box-shadow:
    0 6px 16px -6px rgb(0 0 0 / 40%),
    inset 0 1px 0 rgb(255 255 255 / 25%);
}

.proofread-footer-btn.is-publish.ant-btn:hover:not(:disabled) {
  background: linear-gradient(
    135deg,
    var(--ant-color-primary-hover) 0%,
    var(--ant-color-primary-active) 100%
  );
  border-color: transparent;
  box-shadow:
    0 10px 20px -6px rgb(0 0 0 / 45%),
    inset 0 1px 0 rgb(255 255 255 / 30%);
  transform: translateY(-1px);
}

.proofread-footer-btn.is-publish.ant-btn:disabled {
  box-shadow: none;
  opacity: 0.55;
  transform: none;
}

.proofread-topbar {
  padding: 6px 10px;
  background: var(--ant-color-bg-container);
  border: 1px solid var(--ant-color-border);
  border-radius: 12px;
  box-shadow: 0 1px 3px rgb(0 0 0 / 8%);
}

.proofread-status-tag {
  margin-inline-end: 0;
  border-radius: 999px;
}

.proofread-version-chip {
  padding: 2px 8px;
  font-size: 12px;
  color: var(--ant-color-text-secondary);
  background: var(--ant-color-fill-tertiary);
  border: 1px solid var(--ant-color-border);
  border-radius: 999px;
}

.proofread-zoom-segmented.ant-segmented {
  padding: 2px;
  background: var(--ant-color-fill-tertiary);
  border-radius: 8px;
}

.proofread-zoom-segmented :deep(.ant-segmented-item) {
  color: var(--ant-color-text-tertiary);
  border-radius: 6px;
}

.proofread-zoom-segmented :deep(.ant-segmented-item-selected) {
  color: var(--ant-color-primary);
  background: var(--ant-color-bg-container);
  box-shadow: 0 1px 4px rgb(0 0 0 / 15%);
}

.proofread-pane {
  background:
    radial-gradient(
        circle at 1px 1px,
        var(--ant-color-border) 1px,
        transparent 0
      )
      0 0 / 16px 16px,
    var(--ant-color-fill-quaternary);
  border: 1px solid var(--ant-color-border);
  border-radius: 12px;
  box-shadow: inset 0 1px 3px rgb(0 0 0 / 6%);
}

.proofread-list-pane {
  background: var(--ant-color-bg-container);
  border: 1px solid var(--ant-color-border);
  border-radius: 12px;
  box-shadow: 0 2px 8px rgb(0 0 0 / 8%);
}

.proofread-review-btn.ant-btn {
  height: 28px;
  padding: 0 12px;
  font-weight: 500;
  border-radius: 7px;
  transition: all 0.18s ease;
}

.proofread-review-btn.ant-btn:not(.is-reviewed) {
  color: var(--ant-color-success);
  background: var(--ant-color-success-bg);
  border-color: var(--ant-color-success-border);
}

.proofread-review-btn.ant-btn:not(.is-reviewed):hover:not(:disabled) {
  color: var(--ant-color-success-active);
  background: var(--ant-color-success-bg-hover);
  border-color: var(--ant-color-success-border-hover);
  box-shadow: 0 2px 8px rgb(0 0 0 / 15%);
}

.proofread-review-btn.is-reviewed.ant-btn {
  color: #fff;
  background: linear-gradient(
    135deg,
    var(--ant-color-success) 0%,
    var(--ant-color-success-active) 100%
  );
  border-color: transparent;
  box-shadow: 0 3px 10px -2px rgb(0 0 0 / 25%);
}

.proofread-save-state {
  display: inline-flex;
  gap: 6px;
  align-items: center;
  padding: 3px 10px;
  font-size: 12px;
  color: var(--ant-color-text-tertiary);
  background: var(--ant-color-fill-quaternary);
  border: 1px solid var(--ant-color-border);
  border-radius: 999px;
}

.proofread-save-state::before {
  width: 6px;
  height: 6px;
  content: '';
  background: var(--ant-color-text-quaternary);
  border-radius: 50%;
}

.proofread-save-state.is-saved::before {
  background: var(--ant-color-success);
  box-shadow: 0 0 0 3px var(--ant-color-success-bg);
}

.proofread-save-state.is-error {
  color: var(--ant-color-error);
  border-color: var(--ant-color-error-border);
}

.proofread-save-state.is-error::before {
  background: var(--ant-color-error);
}

.proofread-footer {
  padding: 8px 10px;
  background: var(--ant-color-bg-container);
  border: 1px solid var(--ant-color-border);
  border-radius: 12px;
}
</style>
