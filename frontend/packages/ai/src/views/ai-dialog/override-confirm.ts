import type { AiConfirmOptions, AiDialogPlatform } from '../types';

/** 「不再提示覆盖确认」记忆键（localStorage；浏览器维度） */
export const OVERRIDE_CONFIRM_KEY = 'mud:ai:model-override-confirm-skipped';

export interface OverrideConfirmController {
  overrideConfirmSkipped(): boolean;
  rememberOverrideConfirmSkip(): void;
  confirmOverrideModel(value: string, bound: string): Promise<boolean>;
}

/**
 * 覆盖智能体默认模型前的确认：说明覆盖关系与上下文重置，
 * 提供「本次会话不再提示」记忆；平台未注入复选框能力时回落普通确认。
 */
export function createOverrideConfirm(
  platform: AiDialogPlatform,
  modelDisplayName: (key?: null | string) => string,
  confirmPlatform: (options: AiConfirmOptions) => Promise<boolean>,
): OverrideConfirmController {
  function overrideConfirmSkipped(): boolean {
    try {
      return globalThis.localStorage?.getItem(OVERRIDE_CONFIRM_KEY) === '1';
    } catch {
      return false;
    }
  }

  function rememberOverrideConfirmSkip() {
    try {
      globalThis.localStorage?.setItem(OVERRIDE_CONFIRM_KEY, '1');
    } catch {
      // 隐私模式禁用存储时忽略：仅失去记忆能力，不阻断切换
    }
  }

  async function confirmOverrideModel(
    value: string,
    bound: string,
  ): Promise<boolean> {
    if (overrideConfirmSkipped()) {
      return true;
    }
    const content = `将改用「${modelDisplayName(value)}」（智能体默认为「${modelDisplayName(bound)}」），并开始新会话，当前对话上下文会清空，是否继续？`;
    if (platform.confirmWithCheckbox) {
      const result = await platform.confirmWithCheckbox({
        title: '切换模型（覆盖智能体默认）',
        content,
        okText: '切换',
        cancelText: '取消',
        checkboxLabel: '本次会话不再提示',
      });
      if (result.confirmed && result.checked) {
        rememberOverrideConfirmSkip();
      }
      return result.confirmed;
    }
    return await confirmPlatform({
      title: '切换模型（覆盖智能体默认）',
      content,
      okText: '切换',
      cancelText: '取消',
    });
  }

  return {
    overrideConfirmSkipped,
    rememberOverrideConfirmSkip,
    confirmOverrideModel,
  };
}
