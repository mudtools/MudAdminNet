import type { ID } from '@mud/contracts';
import type { AiMyQuotaVo, AiRuntimeInfo } from '@mud/contracts/ai';
import type { AiApi, AiModelChoiceItem, useAiChat } from '@mud/core/ai';

import { computed, ref, watch } from 'vue';

import { Dialog } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import { errorMessage } from '@/utils/errors';
import {
  buildModelChoices,
  findAgentBoundModelKey,
  resolveEffectiveModelKey,
} from '@mud/core/ai';

import { ensureOnline } from './ensure-online';

/** `@mud/core/ai` 对话状态机实例（组合式函数之间只传参与返回值） */
export type AiChatRuntime = ReturnType<typeof useAiChat>;

export interface AiRuntimeDeps {
  network: { online: boolean };
  /** 切换智能体后使在途历史会话加载失效，由会话导航组合式函数注入 */
  invalidateSessionLoad?: () => void;
}

/**
 * AI 对话运行时：配置、智能体与模型、配额、降级与上下文用量。
 *
 * 额度刷新用请求序号丢弃过期响应；模型切换返回是否已切换，
 * 由聚合层决定关闭弹层与后续的会话刷新。
 */
export function useAiRuntime(
  chat: AiChatRuntime,
  api: AiApi,
  deps: AiRuntimeDeps,
) {
  const config = ref<AiRuntimeInfo>();
  const configLoading = ref(true);
  const configError = ref('');

  const enabled = computed(() => config.value?.enabled === true);
  const agents = computed(() => config.value?.agents ?? []);
  const currentAgent = computed(() =>
    agents.value.find(
      (item) => String(item.agentId) === String(chat.agentId.value),
    ),
  );

  /** 智能体绑定的模型；无智能体作用域时为 null（走默认模型链） */
  const agentBoundModelKey = computed(
    () => findAgentBoundModelKey(agents.value, chat.agentId.value) ?? null,
  );
  /** 知识库作用域不做智能体治理锁定（与 PC 端同口径） */
  const inKnowledgeScope = computed(() => chat.knowledgeBaseId.value !== null);
  const toolRequired = computed(() => (config.value?.tools?.length ?? 0) > 0);
  /** 模型候选：来源标注与工具护栏由 @mud/core/ai 统一计算 */
  const modelChoices = computed<AiModelChoiceItem[]>(() =>
    buildModelChoices({
      agentBoundModelKey: agentBoundModelKey.value,
      models: config.value?.models ?? [],
      toolRequired: toolRequired.value,
      userDefaultModelKey: config.value?.userDefaultModelKey,
    }),
  );
  /** 治理锁定：智能体发布快照禁止覆盖模型（快照缺失视为允许） */
  const modelLocked = computed(
    () =>
      !inKnowledgeScope.value &&
      currentAgent.value?.allowModelOverride === false,
  );
  /** 生效模型解析链：与 PC 端共用同一份口径 */
  const effectiveModelKey = computed(() =>
    resolveEffectiveModelKey({
      agentBoundModelKey: agentBoundModelKey.value,
      chatModelKey: chat.modelKey.value,
      defaultModelKey: config.value?.defaultModelKey,
      models: config.value?.models ?? [],
      userDefaultModelKey: config.value?.userDefaultModelKey,
    }),
  );

  /** 是否覆盖了智能体绑定模型（header「已切换模型 / 恢复默认」入口） */
  const modelOverridden = computed(
    () =>
      agentBoundModelKey.value !== null &&
      effectiveModelKey.value !== agentBoundModelKey.value,
  );

  /** 当前模型是否支持图片：不支持时选图直接拦下，避免上传后才被服务端拒绝 */
  const supportsVision = computed(
    () =>
      config.value?.models.find(
        (item) => item.modelKey === effectiveModelKey.value,
      )?.supportsVision === true,
  );
  const attachmentEnabled = computed(
    () => enabled.value && config.value?.attachmentEnabled === true,
  );
  const maxFiles = computed(() => config.value?.attachmentMaxFiles ?? 5);

  /**
   * 「我的额度」：跟随当前会话绑定模型拉取今日剩余；失败静默降级为空，
   * 额度提示不是主流程，不能因为抖动影响对话页。
   */
  const quota = ref<AiMyQuotaVo | null>(null);
  let quotaRequestSeq = 0;

  async function refreshQuota() {
    const modelKey = chat.modelKey.value;
    const seq = ++quotaRequestSeq;
    if (!enabled.value || !modelKey) {
      quota.value = null;
      return;
    }
    try {
      const result = await api.myQuota(modelKey);
      if (seq === quotaRequestSeq) {
        quota.value = result;
      }
    } catch {
      if (seq === quotaRequestSeq) {
        quota.value = null;
      }
    }
  }

  watch([() => chat.modelKey.value, enabled], () => void refreshQuota());

  /** 双上限全 0 表示不限；否则展示剩余次数与 token（千分位，避免长数字难读） */
  const quotaHint = computed(() => {
    const item = quota.value;
    if (!item) {
      return '';
    }
    if (item.callLimit === 0 && item.tokenLimit === 0) {
      return t('pages.app.ai.runtime.quotaUnlimited');
    }
    return t('pages.app.ai.runtime.quotaRemaining', {
      calls: item.remainingCalls.toLocaleString(),
      tokens: item.remainingTokens.toLocaleString(),
    });
  });

  /** 模型切换入口：锁定时不提供；未锁定时至少两个候选才提供 */
  const modelOptions = computed(() => modelChoices.value);
  const canSwitchModel = computed(
    () => !modelLocked.value && modelChoices.value.length > 1,
  );
  const currentModel = computed(() =>
    modelChoices.value.find(
      (item) => item.modelKey === effectiveModelKey.value,
    ),
  );
  const activeModelLabel = computed(
    () =>
      modelOptions.value.find(
        (item) => item.modelKey === chat.activeModelKey.value,
      )?.displayName ||
      chat.activeModelKey.value ||
      t('pages.app.ai.runtime.fallbackModel'),
  );
  /** 降级提示：按原模型标识记住用户已关闭，同一模型不重复弹出 */
  const degradedDismissed = ref('');
  const degradedVisible = computed(
    () =>
      chat.degradedFrom.value !== '' &&
      chat.degradedFrom.value !== degradedDismissed.value,
  );

  /**
   * 上下文用量：低于阈值不提示，≥80% 警示、≥95% 建议开新会话。
   * 百分比与后端同口径（字符预算），已用 token 是估算值，
   * 两者单位不同，剩余只能用百分比表达，不能拿 budgetTokens 直接减 usedTokens。
   */
  const usage = computed(() => chat.contextUsage.value);
  const usagePercent = computed(() =>
    Math.round((usage.value?.percent ?? 0) * 100),
  );
  const usageRemainPercent = computed(() =>
    Math.max(0, 100 - usagePercent.value),
  );
  const usageTone = computed(() =>
    usagePercent.value >= 95
      ? 'is-danger'
      : usagePercent.value >= 80
        ? 'is-warning'
        : '',
  );

  async function loadConfig() {
    if (!deps.network.online) {
      configError.value = t('pages.app.common.networkOffline');
      configLoading.value = false;
      return;
    }
    configLoading.value = true;
    configError.value = '';
    try {
      config.value = await api.config();
      const defaultAgent = agents.value.find(
        (item) => String(item.agentId) === String(config.value?.defaultAgentId),
      );
      if (!chat.agentId.value) chat.setAgent(defaultAgent?.agentId ?? null);
      if (!chat.modelKey.value) {
        // 初始选中：智能体绑定 > 用户偏好 > 系统默认 > 首个启用项（与 PC 端一致）
        chat.setModel(
          findAgentBoundModelKey(agents.value, chat.agentId.value) ??
            config.value.userDefaultModelKey ??
            config.value.defaultModelKey ??
            config.value.models[0]?.modelKey ??
            '',
        );
      }
    } catch (caught) {
      configError.value = errorMessage(caught, deps.network.online);
    } finally {
      configLoading.value = false;
    }
  }

  /** 切换智能体会清空当前上下文，必须二次确认（与 PC 端同一语义） */
  async function selectAgent(agentId: ID): Promise<boolean> {
    if (String(agentId) === String(chat.agentId.value)) {
      return false;
    }
    try {
      await Dialog.confirm({
        message: t('pages.app.ai.runtime.switchAgentConfirm'),
        title: t('pages.app.ai.runtime.switchAgentTitle'),
      });
    } catch {
      // 用户取消：保持当前智能体
      return false;
    }
    deps.invalidateSessionLoad?.();
    await chat.switchAgent(agentId);
    // 模型跟随智能体：进入新智能体即回落其绑定模型，旧模型不再隐式延续
    const target =
      findAgentBoundModelKey(agents.value, agentId) ??
      config.value?.userDefaultModelKey ??
      config.value?.defaultModelKey ??
      config.value?.models[0]?.modelKey;
    if (target && target !== chat.modelKey.value) chat.setModel(target);
    return true;
  }

  /** 模型显示名（覆盖确认文案用） */
  function modelDisplayName(key?: null | string) {
    return (
      config.value?.models.find((item) => item.modelKey === key)?.displayName ??
      key ??
      ''
    );
  }

  /**
   * 切换模型 = 开始新会话，旧会话仍保留在历史里可回看。
   * 仅「覆盖智能体默认模型」需要二次确认；未绑定智能体或选回绑定模型时直接切换。
   */
  async function selectModel(modelKey: string): Promise<boolean> {
    if (modelLocked.value) {
      return false;
    }
    if (modelKey === effectiveModelKey.value) {
      return true;
    }
    const choice = modelChoices.value.find((m) => m.modelKey === modelKey);
    if (choice?.disabled) return false;
    if (!ensureOnline(deps.network)) {
      return false;
    }
    const bound = agentBoundModelKey.value;
    if (bound && modelKey !== bound) {
      try {
        await Dialog.confirm({
          message: t('pages.app.ai.runtime.overrideModelConfirm', {
            bound: modelDisplayName(bound),
            model: modelDisplayName(modelKey),
          }),
          title: t('pages.app.ai.runtime.switchModelTitle'),
        });
      } catch {
        // 用户取消：保持当前模型
        return false;
      }
    }
    deps.invalidateSessionLoad?.();
    await chat.switchModel(modelKey);
    // 偏好已由 switchModel 落库：本地同步「我的默认」标注，避免等下次加载才更新
    if (config.value) config.value.userDefaultModelKey = modelKey;
    return true;
  }

  /** 恢复智能体绑定模型：生成中不提供，避免打断在途流 */
  async function restoreModel(): Promise<boolean> {
    const bound = agentBoundModelKey.value;
    if (!bound || chat.streaming.value) return false;
    if (effectiveModelKey.value === bound) return false;
    deps.invalidateSessionLoad?.();
    await chat.switchModel(bound);
    if (config.value) config.value.userDefaultModelKey = bound;
    return true;
  }

  function dismissDegraded() {
    degradedDismissed.value = chat.degradedFrom.value;
  }

  return {
    config,
    configLoading,
    configError,
    enabled,
    agents,
    currentAgent,
    agentBoundModelKey,
    effectiveModelKey,
    inKnowledgeScope,
    modelLocked,
    modelOverridden,
    supportsVision,
    attachmentEnabled,
    maxFiles,
    quota,
    quotaHint,
    refreshQuota,
    modelOptions,
    canSwitchModel,
    currentModel,
    activeModelLabel,
    degradedDismissed,
    degradedVisible,
    dismissDegraded,
    usage,
    usagePercent,
    usageRemainPercent,
    usageTone,
    loadConfig,
    selectAgent,
    selectModel,
    restoreModel,
  };
}
