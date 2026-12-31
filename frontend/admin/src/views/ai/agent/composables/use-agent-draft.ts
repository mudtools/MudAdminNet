import type { ID } from '@/api/common';
import type { AiAgentBasicConfig } from '@mud/contracts/ai';
import type { FormInstance } from 'antdv-next';

import type {
  AgentDraftApi,
  AgentDraftForm,
  AgentDraftSkillSubTab,
  AgentDraftTabKey,
  AgentDraftTranslate,
  AgentOptionsApi,
  AgentPreviewPayload,
} from './agent-draft-context';

import { computed, ref } from 'vue';

import { formLabelCol } from '@mud/foundation';

import { applyAgentConfig, buildAgentConfig } from './agent-draft-config';
import { focusFirstFormError } from './agent-draft-error-focus';
import { useAgentDraftOpen } from './agent-draft-open';
import { useAgentDraftRules } from './agent-draft-rules';
import { useAgentDraftSave } from './agent-draft-save';

/** 标签列略宽于全局 100px，给提示图标留位置，避免标签与输入框互相挤压 */
export const AGENT_DRAFT_LABEL_COL = formLabelCol(132);

/**
 * 草稿表单、初始化/重置/脏状态、校验、payload 与保存动作。
 * 不直接操作 modal DOM；壳通过回调注入关闭、锁定与发布事件。
 */
export function useAgentDraft(
  form: AgentDraftForm,
  options: AgentOptionsApi,
  t: AgentDraftTranslate,
): AgentDraftApi {
  const isUpdate = ref(false);
  const loading = ref(false);
  const saving = ref(false);
  /** 会话代次：每次打开/重载成功递增，编排工作区据此复位撤销栈与编译态 */
  const sessionKey = ref(0);
  /** 内置智能体：配置可改，但资产不可删除 */
  const isBuiltIn = ref(false);
  /** 打开/保存成功时的表单快照，用于关闭前判断是否有未保存修改 */
  const initialSnapshot = ref('');
  /** 资产治理字段加载/保存基线：独立于草稿配置判断是否需要资产更新 */
  const assetSnapshot = ref('');
  /** 校验失败摘要：字段分散在 5 个 Tab，只靠切页容易"看不见报错" */
  const validationError = ref('');
  /** 表单容器：校验失败后滚动并聚焦到首个错误字段 */
  const formBodyEl = ref<HTMLElement>();
  const formInstance = ref<FormInstance>();

  const activeTab = ref<AgentDraftTabKey>('basic');
  const skillSubTab = ref<AgentDraftSkillSubTab>('tools');

  /** 低频分组折叠状态：运行配置高级参数默认展开，编排高级项默认收起 */
  const runtimeAdvancedOpen = ref<string[]>(['sampling']);
  const orchestrationAdvancedOpen = ref<string[]>([]);

  /** 编辑态定位草稿版本所需的主键与乐观锁版本 */
  const currentAgentId = ref<ID>();
  const agentVersionId = ref<ID>();
  const draftVersion = ref<number>();
  const assetVersion = ref<number>();

  const rules = useAgentDraftRules(form, options, t, isUpdate, currentAgentId);

  function markPristine(snapshot?: string) {
    initialSnapshot.value = snapshot ?? JSON.stringify(form);
  }

  function serializeAssetFields() {
    return JSON.stringify({
      description: form.description,
      icon: form.icon,
      name: form.name,
      status: form.status,
      visibleDomains: form.visibleDomains,
    });
  }

  function markAssetPristine() {
    assetSnapshot.value = serializeAssetFields();
  }

  /** 复位打开路径的交互态（Tab、关键词、校验摘要） */
  function resetWorkspace() {
    validationError.value = '';
    options.resetSearch();
    activeTab.value = 'basic';
    skillSubTab.value = 'tools';
  }

  const domainOptions = computed<{ label: string; value: string }[]>(() => [
    { label: t('pages.ai.agent.domainAdmin'), value: 'admin' },
    { label: t('pages.ai.agent.domainBiz'), value: 'biz' },
    { label: t('pages.ai.agent.domainApp'), value: 'app' },
  ]);

  const title = computed(() => {
    if (!isUpdate.value) {
      return t('pages.ai.agent.addTitle');
    }
    return isBuiltIn.value
      ? t('pages.ai.agent.editBuiltInTitle')
      : t('pages.ai.agent.editTitle');
  });

  /** 是否有未保存的修改（关闭弹窗前提示，避免误丢 20+ 个字段的编辑） */
  const dirty = computed(() => JSON.stringify(form) !== initialSnapshot.value);
  const assetDirty = computed(
    () => isUpdate.value && serializeAssetFields() !== assetSnapshot.value,
  );

  function focusFirstError(error: unknown) {
    focusFirstFormError(error, {
      activeTab,
      formBodyEl,
      skillSubTab,
      validationError,
      translate: t,
    });
  }

  // 模板 ref 回调对入参类型做结构化校验，这里用 unknown 兜住 Vue 的 VNodeRef 联合类型
  function bindForm(instance: unknown) {
    formInstance.value =
      instance === null || instance === undefined
        ? undefined
        : (instance as FormInstance);
  }

  function bindFormBody(element: unknown) {
    formBodyEl.value =
      element === null || element === undefined
        ? undefined
        : (element as HTMLElement);
  }

  /** 选择器以字符串主键工作，落库字段仍是 ID[]，在边界上做一次归一 */
  function setKnowledgeIds(value: null | string | string[] | undefined) {
    // 雪花 ID 超过 JS 安全整数（2^53）：全程保持字符串，一旦 Number() 就会把
    // 57440807573000192 变成 57440807573000190，保存时被后端判为“知识库不存在”
    const ids = Array.isArray(value) ? value : value ? [value] : [];
    form.knowledgeIds = ids;
  }

  function applyConfig(
    json?: null | string,
    knowledgeIds?: ID[],
    mcpServerIds?: string[],
    subAgentIds?: ID[],
    skillVersionIds?: ID[],
  ) {
    applyAgentConfig(
      form,
      json,
      knowledgeIds,
      mcpServerIds,
      subAgentIds,
      skillVersionIds,
    );
  }

  function buildConfig() {
    return buildAgentConfig(form);
  }

  // 提示词版本只对当前标识有效，切换提示词后由发布时重新解析。
  function resetPromptVersion() {
    form.promptVersion = null;
  }

  /** 关闭知识召回后严格无命中失去意义，联动清零避免保存出矛盾配置 */
  function handleRecallChange(checked: boolean) {
    if (!checked) {
      form.strictNoHit = false;
    }
  }

  /** 内联新建提示词后刷新下拉并选中新提示词 */
  async function promptCreated(promptKey?: string) {
    try {
      await options.refreshPrompts();
    } catch (error) {
      console.error(error);
      window.message.warning(t('pages.ai.agent.optionsLoadFailed'));
      return;
    }
    if (promptKey) {
      form.promptKey = promptKey;
      resetPromptVersion();
    }
  }

  /** 面板内没有选中的真实智能体，基础交互配置直接用当前表单值快照 */
  function openPreview(sink: (payload: AgentPreviewPayload) => void) {
    const versionId = agentVersionId.value;
    if (versionId === undefined || versionId === null || versionId === '') {
      window.message.warning(t('pages.ai.agent.previewNeedSave'));
      return;
    }
    const previewAgentBasic: AiAgentBasicConfig = {
      backgroundImg: form.backgroundImg.trim() || null,
      chatMode: form.chatMode,
      commands: [...form.commands],
      openQuestions: [...form.openQuestions],
      openScript: form.openScript.trim() || null,
      questionRecommend: {
        enabled: form.questionRecommendEnabled,
        prompt: form.questionRecommendPrompt.trim() || null,
      },
    };
    sink({ agentVersionId: versionId, previewAgentBasic });
  }

  const { open } = useAgentDraftOpen({
    agentVersionId,
    applyConfig,
    assetVersion,
    currentAgentId,
    draftVersion,
    form,
    isBuiltIn,
    isUpdate,
    loading,
    markAssetPristine,
    options,
    resetWorkspace,
    sessionKey,
    t,
    markPristine,
  });

  const { save } = useAgentDraftSave({
    agentVersionId,
    assetDirty,
    assetSnapshot,
    assetVersion,
    buildConfig,
    currentAgentId,
    draftVersion,
    focusFirstError,
    form,
    formBodyEl,
    formInstance,
    isUpdate,
    saving,
    serializeAssetFields,
    t,
    markPristine,
    validationError,
  });

  return {
    activeTab,
    agentVersionId,
    applyConfig,
    assetDirty,
    assetVersion,
    bindForm,
    bindFormBody,
    buildConfig,
    contextRules: rules.contextRules,
    currentAgentId,
    dirty,
    domainOptions,
    draftVersion,
    form,
    formRules: rules.formRules,
    handleRecallChange,
    isBuiltIn,
    isUpdate,
    loading,
    markPristine,
    numericRules: rules.numericRules,
    open,
    openPreview,
    orchestrationAdvancedOpen,
    promptCreated,
    resetPromptVersion,
    runtimeAdvancedOpen,
    saveDraft: save,
    saving,
    sessionKey,
    setKnowledgeIds,
    skillSubTab,
    title,
    validationError,
  };
}
