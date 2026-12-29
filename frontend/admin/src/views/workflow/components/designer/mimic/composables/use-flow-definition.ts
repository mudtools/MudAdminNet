import type {
  DefJson,
  HandlerAuthVo,
  TreeVo,
} from '@/api/workflow/designer/model';
import type { FlowDocument } from '@mud/workflow/core';

import type { ComputedRef, Ref } from 'vue';

import { onBeforeUnmount, onMounted, ref } from 'vue';

import { handlerFeedback, queryDefById } from '@/api/workflow/designer';
import { FlowParseError, parseDefinition } from '@mud/workflow/core';
import { Modal } from 'antdv-next';

import { currentFormSchemaText } from './flow-form-schema-text';
import { walkApprovals } from './flow-step-utils';
import { clearDraft, draftKey, readDraft } from './use-flow-draft';

export interface FlowDefinitionDeps {
  baselineSet: (text: string) => void;
  definitionId: ComputedRef<null | string | undefined>;
  disabled: ComputedRef<boolean>;
  document: Ref<FlowDocument>;
  load: (document: FlowDocument, options?: { markSaved?: boolean }) => void;
  loadError: Ref<string>;
  notify: (message: string) => void;
  previewDocument: Ref<FlowDocument | null>;
  previewOpen: Ref<boolean>;
  previewStepId: Ref<null | string>;
  previewStatusText: Ref<string>;
  snapshot: () => string;
  t: (key: string, args?: Record<string, unknown>) => string;
}

export function formatTime(value: Date | number): string {
  const date = typeof value === 'number' ? new Date(value) : value;
  const pad = (num: number) => String(num).padStart(2, '0');
  return `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(
    date.getSeconds(),
  )}`;
}

export function useFlowDefinition(deps: FlowDefinitionDeps) {
  const {
    baselineSet,
    definitionId,
    disabled,
    document,
    load,
    loadError,
    notify,
    previewDocument,
    previewOpen,
    previewStepId,
    previewStatusText,
    snapshot,
    t,
  } = deps;

  const loading = ref(true);
  /** 打开设计器时的原始定义（保存兜底合并事件字段用，见 mergeNodeEvents） */
  const originalDef = ref<DefJson | null>(null);
  const categoryList = ref<TreeVo[]>([]);
  const formPathList = ref<TreeVo[]>([]);
  const nameMap = ref<Record<string, string>>({});
  const draftReady = ref(false);
  const activeDraftKey = ref('');
  /** 已恢复本地草稿的时间戳（毫秒）；非空时顶部展示提示条，保存/发布/手动清除后关闭 */
  const restoredDraftAt = ref<null | number>(null);
  let refreshSeq = 0;
  let documentLoadSeq = 0;
  let versionSelectSeq = 0;

  async function refreshNameMap(source: FlowDocument = document.value) {
    const current = ++refreshSeq;
    const flags = new Set<string>();
    for (const flag of source.applicant.permissionFlag ?? []) {
      if (flag) flags.add(flag);
    }
    walkApprovals(source.steps, (step) => {
      for (const flag of step.permissionFlag ?? []) {
        if (flag) flags.add(flag);
      }
    });
    if (flags.size === 0) {
      if (current === refreshSeq) nameMap.value = {};
      return;
    }
    try {
      const feedback: HandlerAuthVo[] = await handlerFeedback([...flags]);
      if (current !== refreshSeq) return;
      nameMap.value = Object.fromEntries(
        feedback
          .filter((item) => item.handlerName)
          .map((item) => [item.storageId, item.handlerName as string]),
      );
    } catch {
      // 名称回显失败不影响编辑
    }
  }

  async function loadDocument() {
    const current = ++documentLoadSeq;
    loading.value = true;
    loadError.value = '';
    try {
      if (!definitionId.value) {
        throw new Error(t('pages.workflow.mimic.designer.missingId'));
      }
      const def = await queryDefById(definitionId.value);
      if (current !== documentLoadSeq) return;
      originalDef.value = def;
      categoryList.value = def.categoryList ?? [];
      formPathList.value = def.formPathList ?? [];
      const doc = parseDefinition(def);
      load(doc);
      baselineSet(currentFormSchemaText(doc));
      await refreshNameMap();
      if (current !== documentLoadSeq) return;
      initDraft();
    } catch (error) {
      if (current !== documentLoadSeq) return;
      loadError.value =
        error instanceof FlowParseError
          ? error.message
          : t('pages.workflow.mimic.designer.loadFailed');
    } finally {
      if (current === documentLoadSeq) loading.value = false;
    }
  }

  function initDraft() {
    draftReady.value = false;
    if (disabled.value) {
      draftReady.value = true;
      return;
    }
    const key = draftKey(
      definitionId.value ?? document.value.id,
      document.value.flowCode,
    );
    activeDraftKey.value = key;
    const draft = readDraft(key);
    if (draft && draft.snapshot !== snapshot()) {
      Modal.confirm({
        title: t('pages.workflow.mimic.designer.restoreDraftTitle'),
        content: t('pages.workflow.mimic.designer.restoreDraftContent', {
          time: formatTime(draft.savedAt),
        }),
        okText: t('pages.workflow.mimic.designer.restore'),
        cancelText: t('pages.workflow.mimic.designer.discard'),
        onOk: () => {
          try {
            load(JSON.parse(draft.snapshot) as FlowDocument, {
              markSaved: false,
            });
            restoredDraftAt.value = draft.savedAt;
          } catch {
            notify(t('pages.workflow.mimic.designer.draftCorrupted'));
            clearDraft(key);
          }
        },
        onCancel: () => clearDraft(key),
      });
    }
    draftReady.value = true;
  }

  async function handleVersionSelect(id: string) {
    const current = ++versionSelectSeq;
    try {
      const def = await queryDefById(id);
      if (current !== versionSelectSeq) return;
      const historicalDocument = parseDefinition(def);
      await refreshNameMap(historicalDocument);
      if (current !== versionSelectSeq) return;
      previewDocument.value = historicalDocument;
      previewStepId.value = null;
      previewStatusText.value = def.version ? `V${def.version}` : '';
      previewOpen.value = true;
    } catch {
      if (current === versionSelectSeq) {
        notify(t('pages.workflow.mimic.designer.historyLoadFailed'));
      }
    }
  }

  /** 清除本地草稿（仅删缓存，不影响当前编辑内容与已发布版本） */
  function clearRestoredDraft() {
    if (activeDraftKey.value) clearDraft(activeDraftKey.value);
    restoredDraftAt.value = null;
  }

  async function handlePublished() {
    const id = document.value.id;
    if (!id) return;
    const current = ++documentLoadSeq;
    loading.value = false;
    try {
      const def = await queryDefById(id);
      if (current !== documentLoadSeq) return;
      originalDef.value = def;
      const doc = parseDefinition(def);
      load(doc);
      baselineSet(currentFormSchemaText(doc));
      if (activeDraftKey.value) clearDraft(activeDraftKey.value);
      restoredDraftAt.value = null;
      await refreshNameMap();
    } catch {
      if (current === documentLoadSeq) {
        notify(t('pages.workflow.mimic.designer.publishedRefreshFailed'));
      }
    }
  }

  onMounted(() => {
    void loadDocument();
  });

  onBeforeUnmount(() => {
    refreshSeq++;
    documentLoadSeq++;
    versionSelectSeq++;
  });

  return {
    activeDraftKey,
    categoryList,
    clearRestoredDraft,
    draftReady,
    formPathList,
    formatTime,
    handlePublished,
    handleVersionSelect,
    loadDocument,
    loadError,
    loading,
    nameMap,
    originalDef,
    refreshNameMap,
    restoredDraftAt,
  };
}
