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

import { computed, onBeforeUnmount, ref, toRef, watch } from 'vue';

import {
  aiKnowledgeProofreadDiscardDraft,
  aiKnowledgeProofreadPublish,
  aiKnowledgeProofreadRestoreMachine,
  aiKnowledgeProofreadStatus,
  aiKnowledgeProofreadWorkspace,
} from '@/api/ai/knowledge';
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
  createPageState,
  reduceProofreadEditor,
} from './proofread-editor-model';
import ProofreadLineList from './proofread-line-list.vue';
import ProofreadPageCanvas from './proofread-page-canvas.vue';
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
const lastSavedAt = ref<Date | null>(null);
const saveError = ref('');
const conflictOpen = ref(false);
const publishing = ref(false);

const states = ref(new Map<number, ProofreadEditorState>());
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
  const next = reduceProofreadEditor(state, action);
  states.value = new Map(states.value).set(page.value, next);
  sync.rememberPage(page.value, next, baselines.value.get(page.value) ?? []);
  sync.markDirty(page.value);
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
    return;
  }
  try {
    const status = await aiKnowledgeProofreadStatus(
      props.knowledgeId,
      props.documentId,
    );
    workspace.value = { ...workspace.value, ...status };
  } catch {
    // 状态轮询失败不打断编辑，下次轮询自愈
  }
}

let statusTimer: null | ReturnType<typeof setInterval> = null;
watch(
  () => props.open,
  (open) => {
    if (!open) {
      revokeImage();
      if (statusTimer) {
        clearInterval(statusTimer);
        statusTimer = null;
      }
      return;
    }
    void loadWorkspace();
    statusTimer = setInterval(loadStatus, 3000);
  },
  { immediate: true },
);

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
      await loadWorkspace(page.value);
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
      await loadWorkspace(page.value);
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
    originals.value = new Map();
    void loadWorkspace(page.value);
  }
}

onBeforeUnmount(() => {
  revokeImage();
  if (statusTimer) {
    clearInterval(statusTimer);
  }
  sync.clear();
});
</script>

<template>
  <Drawer
    :open="open"
    :size="1440"
    :title="t('pages.ai.knowledge.proofread.title', { name: fileName ?? '' })"
    @close="emit('update:open', false)"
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
          :model-value="String(zoom)"
          :options="[
            { label: '50%', value: '0.5' },
            { label: '75%', value: '0.75' },
            { label: '100%', value: '1' },
            { label: '150%', value: '1.5' },
          ]"
          @change="(value: string) => (zoom = Number(value))"
        />
        <Button
          size="small"
          :type="drawMode ? 'primary' : 'default'"
          @click="drawMode = !drawMode"
        >
          {{ t('pages.ai.knowledge.proofread.drawBox') }}
        </Button>
        <span class="text-xs text-slate-500">
          {{
            t('pages.ai.knowledge.proofread.page', {
              current: page,
              total: workspace?.pageCount ?? 0,
            })
          }}
        </span>
        <Button
          size="small"
          :disabled="page <= 1"
          @click="changePage(page - 1)"
        >
          {{ t('pages.ai.knowledge.proofread.prevPage') }}
        </Button>
        <Button
          size="small"
          :disabled="page >= (workspace?.pageCount ?? 1)"
          @click="changePage(page + 1)"
        >
          {{ t('pages.ai.knowledge.proofread.nextPage') }}
        </Button>
      </div>

      <Alert
        v-if="loadError"
        type="error"
        show-icon
        :message="loadError"
        class="shrink-0"
      />

      <Spin :spinning="loading" class="min-h-0 flex-1">
        <div class="flex h-full min-h-0 gap-3">
          <div
            class="min-w-0 flex-1 overflow-auto rounded border border-slate-200"
          >
            <ProofreadPageCanvas
              :draw-mode="drawMode"
              :image-url="imageUrl"
              :items="currentItems"
              :page-height="workspace?.pageHeight ?? 842"
              :page-width="workspace?.pageWidth ?? 595"
              :selected-key="selectedKey"
              :style="{
                width: `${Math.round((workspace?.pageWidth ?? 595) * zoom)}px`,
              }"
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
            class="min-h-0 flex-1 overflow-hidden rounded border border-slate-200"
          >
            <ProofreadLineList
              :items="currentItems"
              :original-text-of="(key) => originals.get(key) ?? ''"
              :saving="sync.saving.value"
              :selected-key="selectedKey"
              @convert-table="
                (groupKey) => applyAction({ groupKey, type: 'convertTable' })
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
            />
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
            {{ t('pages.ai.knowledge.proofread.restoreMachine') }}
          </Button>
          <Button size="small" @click="resetPage">
            {{ t('pages.common.reset') }}
          </Button>
          <Button size="small" @click="discardDraft">
            {{ t('pages.ai.knowledge.proofread.discardDraft') }}
          </Button>
          <Button size="small" :loading="sync.saving.value" @click="saveDraft">
            {{ t('pages.ai.knowledge.proofread.saveDraft') }}
          </Button>
          <Button
            size="small"
            type="primary"
            :disabled="workspace?.hasActiveProofread || publishing"
            :loading="publishing"
            @click="publish"
          >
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
