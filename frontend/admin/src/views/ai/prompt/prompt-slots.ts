import type { AiPromptSlot } from '@/api/ai/prompt/model';

import { aiPromptSlots } from '@/api/ai/prompt';

let cached: null | Promise<AiPromptSlot[]> = null;

/**
 * 槽位清单只随部署变化：进程内缓存一次，弹窗 / 抽屉 / 列表共用同一份，避免每次打开都请求。
 * 失败不缓存（下次可重试），调用方拿到空数组即视为"没有槽位"。
 */
export function loadPromptSlots(): Promise<AiPromptSlot[]> {
  cached ??= aiPromptSlots()
    .then((rows) => rows ?? [])
    .catch(() => {
      cached = null;
      return [];
    });
  return cached;
}

/** 槽位清单的兜底（未加载完成时列表也能正常渲染，只是没有槽位标签）。 */
export function findSlot(
  slots: AiPromptSlot[],
  promptKey?: null | string,
): AiPromptSlot | undefined {
  const key = (promptKey ?? '').trim();
  return key ? slots.find((slot) => slot.key === key) : undefined;
}

/**
 * 变量占位符文本。
 * 必须放在脚本里而不是模板插值里：模板写成 `{{ `{{${name}}}` }}` 会让 Vue 模板解析器
 * 在第一个 `}}` 处提前结束插值（报 Unexpected end of expression）。
 */
export function variableToken(name: string): string {
  return `{{${name}}}`;
}
