import type { AiMyQuotaVo } from '@mud/contracts/ai';

import type { ComputedRef } from 'vue';

import type { AiDialogPlatform } from '../types';

import { computed, ref, watch } from 'vue';

/**
 * 「我的额度」状态：跟随当前模型拉取生效上限与今日已用量。
 * 失败静默降级为空（额度提示不是主流程，不能因为抖动把对话页弄挂）。
 */
export function createQuotaState(
  platform: AiDialogPlatform,
  selectedModelKey: ComputedRef<string | undefined>,
  enabled: ComputedRef<boolean>,
) {
  const quota = ref<AiMyQuotaVo | null>(null);
  const quotaHint = computed(() =>
    quota.value ? (platform.formatQuotaHint?.(quota.value) ?? '') : '',
  );
  let quotaRequestSeq = 0;

  async function refreshQuota() {
    const modelKeyValue = selectedModelKey.value;
    const seq = ++quotaRequestSeq;
    if (!enabled.value || !modelKeyValue || !platform.formatQuotaHint) {
      quota.value = null;
      return;
    }
    try {
      const result = await platform.api.myQuota(modelKeyValue);
      // 序号丢弃过期响应：连续切换模型时旧请求不得覆盖新模型的额度
      if (seq === quotaRequestSeq) {
        quota.value = result;
      }
    } catch {
      if (seq === quotaRequestSeq) {
        quota.value = null;
      }
    }
  }

  watch([selectedModelKey, enabled], () => void refreshQuota(), {
    immediate: true,
  });

  return { quota, quotaHint, refreshQuota };
}
