import type {
  AiKnowledge,
  AiKnowledgePayload,
  AiKnowledgeUpdatePayload,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import type { KnowledgeTranslator } from './model';
import type { ChangeSummary, KnowledgeFocusGroup } from './types';

import { computed, h, nextTick, ref } from 'vue';

import { aiKnowledgeAdd, aiKnowledgeUpdate } from '@/api/ai/knowledge';
import { useI18n } from '@mud/ui/locales';
import { message, Modal } from 'antdv-next';

import {
  createKnowledgeFormRules,
  createKnowledgeOptions,
} from './form-config';
import {
  buildPayload,
  collectChanges,
  countByArea,
  createDefaults,
  fieldFocusGroup,
  fromRecord,
  restoreArea,
} from './model';

export interface UseKnowledgeFormOptions {
  /** 复用同一抽屉实例时清掉上一次打开残留的校验提示 */
  clearValidate: () => void;
  closeDrawer: () => Promise<unknown>;
  getFormBody: () => HTMLElement | null | undefined;
  lockDrawer: (locked: boolean) => void;
  notifyCreated: (id: ID) => void;
  notifyReload: () => void;
  validateForm: () => Promise<unknown>;
}

type TriStateKey =
  'autoQuestions' | 'claimFilterEnabled' | 'parentChild' | 'vectorOnly';

/**
 * 知识库表单状态与提交编排：默认值/回填/载荷/变更分类来自字段描述表，
 * 本函数只负责状态、校验聚焦、保存与关闭拦截。
 */
export function useKnowledgeForm(options: UseKnowledgeFormOptions) {
  const { t } = useI18n() as unknown as { t: KnowledgeTranslator };

  const loading = ref(false);
  const currentRecord = ref<AiKnowledge | null>(null);
  const embeddingLoaded = ref(false);
  const embeddingHasOptions = ref(true);
  const activeGroups = ref<KnowledgeFocusGroup[]>([]);
  /** 打开面板与保存成功时的表单快照，用于关闭前判断是否有未保存修改 */
  const initialSnapshot = ref('');
  const formData = ref<AiKnowledgePayload>(createDefaults());

  const dirty = computed(
    () => JSON.stringify(formData.value) !== initialSnapshot.value,
  );

  function markPristine() {
    initialSnapshot.value = JSON.stringify(formData.value);
  }

  /** 三态开关（沿用/开/关）与库级布尔值（null/false/true）之间的双向映射 */
  function triStateModel(key: TriStateKey) {
    return computed<string>({
      get: () => {
        const value = formData.value[key];
        if (value === null || value === undefined) {
          return 'inherit';
        }
        return value ? 'on' : 'off';
      },
      set: (next: string) => {
        formData.value[key] = next === 'inherit' ? null : next === 'on';
      },
    });
  }

  const autoQuestionsModel = triStateModel('autoQuestions');
  const claimFilterModel = triStateModel('claimFilterEnabled');
  const parentChildModel = triStateModel('parentChild');
  const vectorOnlyModel = triStateModel('vectorOnly');

  const {
    autoQuestionsOptions,
    claimFilterOptions,
    ocrModeOptions,
    parentChildOptions,
    presetOptions,
    vectorOnlyOptions,
  } = createKnowledgeOptions(t);

  /** rank feature 开关是纯布尔语义（无「沿用」档），表单内归一化为 boolean */
  const rankFeatureModel = computed({
    get: () => formData.value.rankFeatureEnabled ?? false,
    set: (value: boolean) => {
      formData.value.rankFeatureEnabled = value;
    },
  });

  const rules = createKnowledgeFormRules(t);

  const chunkingCustomized = computed(() =>
    countByArea(formData.value, 'chunking'),
  );
  const retrievalCustomized = computed(() =>
    countByArea(formData.value, 'retrieval'),
  );

  /** 折叠标题带上自定义条数，收起时也能看出「这里被改过」 */
  function sectionTitle(base: string, count: number): string {
    return count > 0
      ? `${base} · ${t('pages.ai.knowledge.sectionCustomized', { count })}`
      : base;
  }

  const chunkingTitle = computed(() =>
    sectionTitle(
      t('pages.ai.knowledge.sectionChunking'),
      chunkingCustomized.value,
    ),
  );
  const retrievalTitle = computed(() =>
    sectionTitle(
      t('pages.ai.knowledge.sectionRetrieval'),
      retrievalCustomized.value,
    ),
  );

  function restoreChunking() {
    restoreArea(formData.value, 'chunking');
    message.success(t('pages.ai.knowledge.restoredToGlobal'));
  }

  function restoreRetrieval() {
    restoreArea(formData.value, 'retrieval');
    message.success(t('pages.ai.knowledge.restoredToGlobal'));
  }

  /** 校验失败：展开错误所在分组、滚动并聚焦，避免「点了保存但看不见哪里错了」 */
  function focusFirstError(error: unknown) {
    const fields =
      (error as { errorFields?: { name?: (number | string)[] }[] })
        ?.errorFields ?? [];
    const field = fields[0]?.name?.[0];
    const group =
      typeof field === 'string' ? fieldFocusGroup(field) : undefined;
    if (group && !activeGroups.value.includes(group)) {
      activeGroups.value = [...activeGroups.value, group];
    }
    void nextTick(() => {
      const item = options
        .getFormBody()
        ?.querySelector('.ant-form-item-has-error');
      item?.scrollIntoView({ behavior: 'smooth', block: 'center' });
      item?.querySelector<HTMLElement>('input, textarea')?.focus();
    });
  }

  function handleEmbeddingError(error: unknown) {
    // 拉取失败：标记为已加载且无可选，展示引导提示且不阻断保存
    embeddingLoaded.value = true;
    embeddingHasOptions.value = false;
    message.error(
      error instanceof Error
        ? error.message
        : t('pages.ai.knowledge.modelLoadFailed'),
    );
  }

  function handleRerankError(error: unknown) {
    message.warning(
      error instanceof Error
        ? error.message
        : t('pages.ai.knowledge.rerankModelsLoadFailed'),
    );
  }

  function handleVisionError(error: unknown) {
    message.warning(
      error instanceof Error
        ? error.message
        : t('pages.ai.knowledge.visionModelsLoadFailed'),
    );
  }

  function handleEmbeddingLoaded(loadedOptions: unknown[]) {
    embeddingLoaded.value = true;
    embeddingHasOptions.value = loadedOptions.length > 0;
  }

  /** 一次确认说清「改了什么、要付出什么代价」，替代原先串行的两次弹窗 */
  async function confirmChanges(changes: ChangeSummary): Promise<boolean> {
    const count = currentRecord.value?.documentCount ?? 0;
    const blocks = [
      h('div', t('pages.ai.knowledge.confirmRebuildIntro', { count })),
      h('div', { class: 'font-medium' }, changes.rebuild.join('、')),
    ];
    if (changes.immediate.length > 0) {
      blocks.push(
        h(
          'div',
          { class: 'mt-1' },
          t('pages.ai.knowledge.confirmImmediateIntro'),
        ),
        h('div', { class: 'font-medium' }, changes.immediate.join('、')),
      );
    }
    return await new Promise<boolean>((resolve) => {
      Modal.confirm({
        title: t('pages.ai.knowledge.confirmSaveTitle'),
        content: h('div', { class: 'flex flex-col gap-2' }, blocks),
        okText: t('pages.ai.knowledge.confirmModify'),
        cancelText: t('pages.common.cancel'),
        onCancel: () => resolve(false),
        onOk: () => resolve(true),
      });
    });
  }

  async function submit() {
    try {
      await options.validateForm();
    } catch (error) {
      focusFirstError(error);
      return;
    }
    const payload = buildPayload(formData.value);
    const changes = collectChanges(currentRecord.value, payload, t);
    // 仅重建索引类改动需要确认；只改查询期参数直接保存（与既有行为一致）
    if (currentRecord.value && changes.rebuild.length > 0) {
      if (!(await confirmChanges(changes))) {
        return;
      }
    }
    options.lockDrawer(true);
    try {
      if (currentRecord.value) {
        const update: AiKnowledgeUpdatePayload = {
          ...payload,
          id: currentRecord.value.id,
          version: currentRecord.value.version ?? 1,
        };
        await aiKnowledgeUpdate(update);
        message.success(t('pages.ai.knowledge.saveSuccess'));
      } else {
        const id = await aiKnowledgeAdd(payload);
        // 创建成功的「去上传文档」引导由列表页给出（抽屉内无法跳转标签页）
        options.notifyCreated(id);
      }
      markPristine();
      options.notifyReload();
      await options.closeDrawer();
    } catch (caught) {
      if (caught instanceof Error) {
        message.error(caught.message);
      }
    } finally {
      options.lockDrawer(false);
    }
  }

  async function beforeClose(): Promise<boolean> {
    if (!dirty.value) {
      return true;
    }
    return await new Promise<boolean>((resolve) => {
      Modal.confirm({
        title: t('pages.ai.knowledge.discardTitle'),
        content: t('pages.ai.knowledge.discardContent'),
        okText: t('pages.ai.knowledge.discardOk'),
        cancelText: t('pages.ai.knowledge.continueEditing'),
        onCancel: () => resolve(false),
        onOk: () => resolve(true),
      });
    });
  }

  /** 打开回填：编辑态按记录还原，新增态使用默认值 */
  async function open(record: AiKnowledge | null) {
    currentRecord.value = record;
    activeGroups.value = [];
    formData.value = record ? fromRecord(record) : createDefaults();
    markPristine();
    await nextTick();
    options.clearValidate();
  }

  return {
    activeGroups,
    autoQuestionsModel,
    autoQuestionsOptions,
    claimFilterModel,
    claimFilterOptions,
    chunkingCustomized,
    chunkingTitle,
    currentRecord,
    embeddingHasOptions,
    embeddingLoaded,
    formData,
    handleEmbeddingError,
    handleEmbeddingLoaded,
    handleRerankError,
    handleVisionError,
    loading,
    ocrModeOptions,
    parentChildModel,
    parentChildOptions,
    presetOptions,
    rankFeatureModel,
    restoreChunking,
    restoreRetrieval,
    retrievalCustomized,
    retrievalTitle,
    rules,
    vectorOnlyModel,
    vectorOnlyOptions,
    beforeClose,
    open,
    submit,
  };
}
