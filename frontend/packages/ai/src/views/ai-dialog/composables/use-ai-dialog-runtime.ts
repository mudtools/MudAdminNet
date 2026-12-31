import type { AiAgentOption, AiRuntimeInfo } from '@mud/contracts/ai';
import type { AiActiveSessionSnapshot } from '@mud/core/ai';

import type { Ref } from 'vue';

import type { AiConfirmOptions, AiDialogPlatform } from '../../types';
import type { AiDialogChat } from '../composable-types';
import type { AiDialogProps } from '../dialog-props';
import type { AiDialogSessionControls } from '../session-controls';

import { computed, ref, watch } from 'vue';

import {
  findAgentBoundModelKey,
  readActiveAiSession,
  resolveEffectiveModelKey,
} from '@mud/core/ai';

import { buildModelOptions } from '../../model-options';
import { createModelSwitch } from '../model-switch';
import { createOverrideConfirm } from '../override-confirm';
import { createQuotaState } from '../quota';
import { useIsScoped, usePersistActiveSession } from '../scope';

/**
 * 运行时组合式函数：配置 / 智能体与模型 / 权限派生 / 模型覆盖确认 / 配额。
 * 输入聊天状态机、props 与平台能力，输出壳模板所需的状态与切换动作。
 */
export { OVERRIDE_CONFIRM_KEY } from '../override-confirm';
export function useAiDialogRuntime(
  chat: AiDialogChat,
  props: AiDialogProps,
  platform: AiDialogPlatform,
  options: {
    /** 唯一确认入口（由 actions 提供，消除浏览器 confirm 兜底重复） */
    confirmPlatform: (options: AiConfirmOptions) => Promise<boolean>;
    /** 首屏引导态：与会话组合式函数共享同一开关，由壳持有并注入 */
    picking?: Ref<boolean>;
    sessionControls: AiDialogSessionControls;
  },
) {
  const config = ref<AiRuntimeInfo>();
  const configLoading = ref(true);
  const configError = ref('');
  const draft = ref('');
  // 深链预置只落一次草稿，避免与用户后续输入互相覆盖
  const initialPromptApplied = ref(false);
  watch(
    () => props.initialPrompt,
    (value) => {
      if (initialPromptApplied.value || !value) {
        return;
      }
      initialPromptApplied.value = true;
      draft.value = value;
    },
    { immediate: true },
  );

  /** 首屏引导态：多智能体时先展示卡片墙（单智能体直接进对话） */
  const picking = options.picking ?? ref(false);
  /** 缺已发布智能体时的降级开关：点「先直接体验基础对话」后进入默认编排 */
  const basicChatFallback = ref(false);

  const isScoped = useIsScoped(props);
  const persistActiveSession = usePersistActiveSession(props, isScoped);

  const enabled = computed(() => config.value?.enabled === true);
  /** 附件入口：总开关 + 管理员附件开关同时打开 */
  const attachmentEnabled = computed(
    () => enabled.value && config.value?.attachmentEnabled === true,
  );

  const canManageModels = computed(() =>
    platform.hasPermission('ai:model:list'),
  );
  /** 「有未发布改动」只对能编辑智能体的人展示：业务端/移动端看不到草稿概念 */
  const canManageAgents = computed(() =>
    platform.hasPermission('ai:agent:edit'),
  );
  /**
   * 上传走 `/ai/attachment`（仅要求 ai:chat:use，与对话同权限），
   * 因此业务端不再需要文件管理权限；可达本页即可上传，服务端仍会二次校验。
   */
  const canUpload = computed(() => attachmentEnabled.value);

  const agentOptions = computed<AiAgentOption[]>(
    () => config.value?.agents ?? [],
  );
  const selectedAgent = computed(() =>
    agentOptions.value.find(
      (item) => String(item.agentId) === String(chat.agentId.value),
    ),
  );
  const selectedAgentBasic = computed(() => selectedAgent.value?.basic);

  /**
   * 追问推荐开关：优先跟随草稿预览配置，其次当前选中的真实智能体；
   * 两者都缺失时不动本地状态（保持上一次值）。
   */
  watch(
    [selectedAgentBasic, () => props.previewAgentBasic],
    ([basic, previewBasic]) => {
      const source = previewBasic ?? basic;
      if (source) {
        chat.setQuestionRecommend(source.questionRecommend);
      }
    },
    { immediate: true },
  );

  /**
   * 当前智能体绑定的模型（覆盖显性化的基准线）：
   * 库内问答与默认编排（未进入智能体）返回 null，模型按用户偏好/系统默认链解析。
   */
  const agentBoundModelKey = computed(
    () =>
      findAgentBoundModelKey(agentOptions.value, chat.agentId.value) ?? null,
  );

  /** 治理锁定：智能体发布快照禁止用户切换模型（快照缺失视为允许） */
  const modelLocked = computed(
    () => !isScoped.value && selectedAgent.value?.allowModelOverride === false,
  );

  /** 模型显示名（切换确认文案用） */
  function modelDisplayName(key?: null | string) {
    return (
      config.value?.models.find((item) => item.modelKey === key)?.displayName ??
      key ??
      '—'
    );
  }

  /**
   * 模型下拉：来源标注——智能体绑定 > 用户偏好 > 系统默认，
   * 有智能体作用域时不再展示"（默认）"系统标注，避免三级标签认知过载。
   * 能力护栏前置：部署存在可用工具而模型不支持时直接禁用并给原因。
   */
  const toolRequired = computed(() => (config.value?.tools?.length ?? 0) > 0);
  const modelOptions = computed(() =>
    buildModelOptions({
      agentBoundModelKey: agentBoundModelKey.value,
      models: config.value?.models ?? [],
      toolRequired: toolRequired.value,
      userDefaultModelKey: config.value?.userDefaultModelKey,
    }),
  );

  /**
   * 选中项：本地已选（会话绑定/用户切换）> 智能体绑定 > 用户上次选择 > 系统默认 > 列表首个。
   * 智能体绑定优先于用户偏好：个人偏好只影响"未进入智能体时"的初始选中。
   */
  const selectedModelKey = computed(() =>
    resolveEffectiveModelKey({
      agentBoundModelKey: agentBoundModelKey.value,
      chatModelKey: chat.modelKey.value,
      defaultModelKey: config.value?.defaultModelKey,
      models: config.value?.models ?? [],
      userDefaultModelKey: config.value?.userDefaultModelKey,
    }),
  );

  /** 当前模型是否支持图片输入（不支持时选图直接拦下，避免上传后才被服务端拒绝） */
  const currentModelSupportsVision = computed(
    () =>
      config.value?.models.find(
        (item) => item.modelKey === selectedModelKey.value,
      )?.supportsVision === true,
  );

  /** 「我的额度」：跟随当前模型刷新（请求序号丢弃过期响应） */
  const quotaState = createQuotaState(platform, selectedModelKey, enabled);

  function goModelConfig() {
    platform.openModelConfig?.();
  }

  function goAgentConfig() {
    platform.openAgentConfig?.();
  }

  /** 覆盖智能体默认模型的确认（含 localStorage 记忆与复选框回落） */
  const overrideConfirm = createOverrideConfirm(
    platform,
    modelDisplayName,
    options.confirmPlatform,
  );

  /** 智能体 / 模型切换（覆盖确认与偏好同步在辅助模块内） */
  const modelSwitch = createModelSwitch(chat, {
    agentBoundModelKey,
    agentOptions,
    config,
    confirmPlatform: options.confirmPlatform,
    getLockAgent: () => props.lockAgent === true,
    overrideConfirm,
    picking,
    selectedModelKey,
    sessionControls: options.sessionControls,
  });

  /** 配置加载序号：丢弃过期响应，避免重复触发时旧配置覆盖新配置 */
  let configSeq = 0;

  /**
   * 加载运行时配置并按深链/默认智能体完成首屏选中。
   * `restorer` 由壳注入（sessions.restoreActiveSession），用于按本地定位恢复上次对话。
   */
  async function loadConfig(
    restorer?: (candidate: AiActiveSessionSnapshot | null) => Promise<boolean>,
  ) {
    const seq = ++configSeq;
    configLoading.value = true;
    configError.value = '';
    basicChatFallback.value = false;
    // 深链指定智能体时不抢回上次会话，避免覆盖用户明确的跳转目标
    const restoreCandidate =
      persistActiveSession.value && props.initialAgentId === null
        ? readActiveAiSession()
        : null;
    try {
      const nextConfig = await platform.api.config();
      if (seq !== configSeq) {
        return;
      }
      config.value = nextConfig;
      const initialAgent = props.initialAgentId
        ? config.value?.agents?.find(
            (item) => String(item.agentId) === String(props.initialAgentId),
          )
        : undefined;
      if (isScoped.value) {
        // 库内问答：作用域已由页面锁定，不能再选智能体（同传两个作用域会被服务端拒绝）
        chat.setAgent(null);
        picking.value = false;
      } else if (initialAgent) {
        // 深链指定智能体：直接进入该智能体会话，不再让用户重复挑选
        chat.setAgent(initialAgent.agentId);
        picking.value = false;
      } else {
        const defaultAgent = config.value?.agents?.find(
          (item) =>
            String(item.agentId) === String(config.value?.defaultAgentId),
        );
        chat.setAgent(defaultAgent?.agentId ?? null);
        // 引导态：仅多智能体时展示卡片墙；单智能体直接进对话，避免一张卡空转
        picking.value =
          props.enableAgentPicker === true &&
          (config.value?.agents?.length ?? 0) > 1;
      }
      if (!chat.modelKey.value) {
        // 初始选中：智能体绑定 > 用户上次选择 > 系统默认 > 首个启用项。
        const agentBound = isScoped.value
          ? undefined
          : chat.agentId.value !== null
            ? findAgentBoundModelKey(agentOptions.value, chat.agentId.value)
            : undefined;
        chat.setModel(
          agentBound ??
            config.value?.userDefaultModelKey ??
            config.value?.defaultModelKey ??
            config.value?.models[0]?.modelKey ??
            '',
        );
      }
      if (config.value?.enabled && !isScoped.value) {
        if (restoreCandidate && !chat.sessionId.value) {
          // 先取会话列表拿到权威绑定元数据，再按服务端轮次恢复上次对话
          await options.sessionControls.refreshSessions();
          if (seq !== configSeq) {
            return;
          }
          if (restorer) {
            await restorer(restoreCandidate);
          }
        } else {
          void options.sessionControls.refreshSessions();
        }
      }
    } catch (caught) {
      if (seq === configSeq) {
        configError.value =
          caught instanceof Error ? caught.message : 'AI 能力信息加载失败';
      }
    } finally {
      if (seq === configSeq) {
        configLoading.value = false;
      }
    }
  }

  return {
    agentBoundModelKey,
    agentOptions,
    attachmentEnabled,
    basicChatFallback,
    canManageAgents,
    canManageModels,
    canUpload,
    config,
    configError,
    configLoading,
    currentModelSupportsVision,
    draft,
    enabled,
    goAgentConfig,
    goModelConfig,
    handleAgentChange: modelSwitch.handleAgentChange,
    handleModelChange: modelSwitch.handleModelChange,
    handleRestoreModel: modelSwitch.handleRestoreModel,
    isScoped,
    loadConfig,
    modelLocked,
    modelOptions,
    picking,
    quota: quotaState.quota,
    quotaHint: quotaState.quotaHint,
    refreshQuota: quotaState.refreshQuota,
    selectedAgentBasic,
    selectedModelKey,
  };
}
