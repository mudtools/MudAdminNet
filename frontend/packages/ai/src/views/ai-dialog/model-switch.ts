import type { ID } from '@mud/contracts';
import type { AiAgentOption, AiRuntimeInfo } from '@mud/contracts/ai';

import type { ComputedRef, Ref } from 'vue';

import type { AiConfirmOptions } from '../types';
import type { AiDialogChat } from './composable-types';
import type { OverrideConfirmController } from './override-confirm';
import type { AiDialogSessionControls } from './session-controls';

import { findAgentBoundModelKey } from './agent-model';

export interface ModelSwitchOptions {
  agentBoundModelKey: ComputedRef<null | string>;
  agentOptions: ComputedRef<AiAgentOption[]>;
  config: Ref<AiRuntimeInfo | undefined>;
  confirmPlatform: (options: AiConfirmOptions) => Promise<boolean>;
  /** 锁定态（草稿预览调试）禁止在面板内换智能体 */
  getLockAgent: () => boolean;
  overrideConfirm: OverrideConfirmController;
  picking: Ref<boolean>;
  selectedModelKey: ComputedRef<string | undefined>;
  sessionControls: AiDialogSessionControls;
}

/**
 * 智能体与模型切换：切换智能体会话上下文、覆盖智能体默认模型前确认、
 * 一键还原绑定模型。三者都要作废在途历史加载并同步用户偏好标注。
 */
export function createModelSwitch(
  chat: AiDialogChat,
  options: ModelSwitchOptions,
) {
  /** 切换智能体：确认后切会话，并让模型回落到新智能体的绑定模型 */
  async function handleAgentChange(value: ID | null): Promise<void> {
    if (options.getLockAgent()) {
      return;
    }
    const next = value ?? null;
    if (
      (chat.agentId.value === null && next === null) ||
      String(chat.agentId.value) === String(next)
    ) {
      return;
    }
    if (
      await options.confirmPlatform({
        title: '切换智能体',
        content:
          '切换智能体后将清空当前显示，下一轮按新发布版本重新开始，是否继续？',
        okText: '切换',
        cancelText: '取消',
      })
    ) {
      options.picking.value = false;
      options.sessionControls.invalidateSessionLoad();
      await chat.switchAgent(next);
      // 模型跟随智能体：进入新智能体即回落其绑定模型，
      // 旧模型若非该智能体默认则不再隐式延续
      const target =
        findAgentBoundModelKey(options.agentOptions.value, next) ??
        options.config.value?.userDefaultModelKey ??
        options.config.value?.defaultModelKey ??
        options.config.value?.models[0]?.modelKey;
      if (target && target !== chat.modelKey.value) {
        chat.setModel(target);
      }
    }
  }

  /**
   * 切换模型 = 开始新会话（服务端会话与本地消息一起清空）。
   * 仅「覆盖智能体默认模型」需要确认；未覆盖时直接切换。
   */
  async function handleModelChange(value: string): Promise<void> {
    if (!value || value === options.selectedModelKey.value) {
      return;
    }
    const bound = options.agentBoundModelKey.value;
    if (bound !== null && value !== bound) {
      if (!(await options.overrideConfirm.confirmOverrideModel(value, bound))) {
        return;
      }
    }
    options.sessionControls.invalidateSessionLoad();
    await chat.switchModel(value);
    // 偏好已由 switchModel 落库：本地同步「我的默认」标注，避免等下次加载才更新
    if (options.config.value) {
      options.config.value.userDefaultModelKey = value;
    }
    options.sessionControls.refreshSessionsIfVisible();
  }

  /** 恢复智能体默认模型（一键还原；上下文重置由下一轮服务端阶段提示告知） */
  async function handleRestoreModel(): Promise<void> {
    const bound = options.agentBoundModelKey.value;
    if (
      !bound ||
      options.selectedModelKey.value === bound ||
      chat.streaming.value
    ) {
      return;
    }
    options.sessionControls.invalidateSessionLoad();
    await chat.switchModel(bound);
    if (options.config.value) {
      options.config.value.userDefaultModelKey = bound;
    }
    options.sessionControls.refreshSessionsIfVisible();
  }

  return { handleAgentChange, handleModelChange, handleRestoreModel };
}
