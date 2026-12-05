import type { AiModelTestResult } from '@/api/ai/model/model';

import { $t } from '@/locales';

/**
 * 连通性测试结果统一提示（列表页「测试」与抽屉「测试连接」共用）：
 * 成功走轻提示，失败弹窗展示上游摘要（长文本需要可复制的弹窗，message 会被截断/自动消失）。
 */
export function showTestResult(result: AiModelTestResult) {
  if (result.success) {
    window.message.success(
      $t('pages.ai.model.testSuccess', { latency: result.latencyMs }),
    );
    return;
  }
  window.modal.warning({
    title: $t('pages.ai.model.testFailedTitle'),
    content: result.message ?? $t('pages.ai.model.testNoMessage'),
  });
}
