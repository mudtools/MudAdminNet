import type { ID } from '@mud/contracts';
import type { AiMyQuotaVo, AiRuntimeInfo } from '@mud/contracts/ai';
import type { AiApi, useAiChat } from '@mud/core/ai';

import { computed, ref, watch } from 'vue';

import { Dialog, showToast } from '@/adapters/mobile-ui';
import { errorMessage } from '@/utils/errors';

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
  /** 当前模型是否支持图片：不支持时选图直接拦下，避免上传后才被服务端拒绝 */
  const supportsVision = computed(
    () =>
      config.value?.models.find((item) => item.modelKey === chat.modelKey.value)
        ?.supportsVision === true,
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
      return '今日额度：不限';
    }
    return `今日剩余 ${item.remainingCalls.toLocaleString()} 次 / ${item.remainingTokens.toLocaleString()} token`;
  });

  /** 模型切换：仅在配置了多个模型时提供入口 */
  const modelOptions = computed(() => config.value?.models ?? []);
  const canSwitchModel = computed(() => modelOptions.value.length > 1);
  const currentModel = computed(() =>
    modelOptions.value.find((item) => item.modelKey === chat.modelKey.value),
  );
  const activeModelLabel = computed(
    () =>
      modelOptions.value.find(
        (item) => item.modelKey === chat.activeModelKey.value,
      )?.displayName ||
      chat.activeModelKey.value ||
      '备用模型',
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
      configError.value = '网络已断开，请恢复连接后重试。';
      configLoading.value = false;
      return;
    }
    configLoading.value = true;
    configError.value = '';
    try {
      config.value = await api.config();
      if (!chat.modelKey.value) {
        chat.setModel(
          config.value.userDefaultModelKey ??
            config.value.defaultModelKey ??
            config.value.models[0]?.modelKey ??
            '',
        );
      }
      const defaultAgent = agents.value.find(
        (item) => String(item.agentId) === String(config.value?.defaultAgentId),
      );
      if (!chat.agentId.value) {
        chat.setAgent(defaultAgent?.agentId ?? null);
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
        message: '切换智能体后将清空当前对话，是否继续？',
        title: '切换智能体',
      });
    } catch {
      // 用户取消：保持当前智能体
      return false;
    }
    deps.invalidateSessionLoad?.();
    await chat.switchAgent(agentId);
    return true;
  }

  /** 切换模型：开始新会话，旧会话仍保留在历史里可回看 */
  async function selectModel(modelKey: string): Promise<boolean> {
    if (modelKey === chat.modelKey.value) {
      return true;
    }
    if (!ensureOnline()) {
      return false;
    }
    try {
      await Dialog.confirm({
        message: '切换模型将开始新会话，历史会话仍会保留。',
        title: '切换模型',
      });
    } catch {
      return false;
    }
    await chat.switchModel(modelKey);
    return true;
  }

  /** 离线时所有会发请求的动作都先拦下，避免「转圈后失败」 */
  function ensureOnline() {
    if (deps.network.online) {
      return true;
    }
    showToast({ message: '网络已断开，请恢复连接后重试', type: 'fail' });
    return false;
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
  };
}
