import type { AiModelTestResult } from '@/api/system/ai-model/model';

/**
 * 连通性测试结果统一提示（列表页「测试」与抽屉「测试连接」共用）：
 * 成功走轻提示，失败弹窗展示上游摘要（长文本需要可复制的弹窗，message 会被截断/自动消失）。
 */
export function showTestResult(result: AiModelTestResult) {
  if (result.success) {
    window.message.success(`连通正常（${result.latencyMs} ms）`);
    return;
  }
  window.modal.warning({
    title: '连通性测试失败',
    content: result.message ?? '上游未返回错误信息',
  });
}
