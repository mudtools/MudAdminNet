import { SseStreamError } from '../sse/index.js';

/** SSE `error` 帧载荷（前端只按 code 分流，不解析文案） */
export interface ChatErrorPayload {
  code?: string;
  message?: string;
}

const CODE_MESSAGES: Record<string, string> = {
  rate_limited: '请求过于频繁，请稍后重试',
  quota_exceeded: '该模型今日调用次数已达上限，请明天再试或切换其他模型',
  model_unavailable: 'AI 能力未启用：请联系管理员在「AI 模型配置」中启用模型',
  agent_unavailable: '智能体暂不可用：请联系管理员发布智能体或检查受众配置',
  model_locked: '该智能体已锁定模型，如需更换请联系管理员',
  consent_required: '请先确认上传内容使用条款后再发送附件',
  upstream_error: 'AI 服务调用失败，请稍后重试',
  retrieval_unavailable:
    '知识检索服务暂不可用，请稍后重试；这不是知识库无相关内容',
  scope_conflict: '不能同时指定智能体与知识库，请只保留一个作用域',
  scope_unavailable: '知识库不可用',
};

/**
 * 解析 `error` 帧：已知 code 优先用固定文案，未知 code 回落后端 message。
 * 后端会对上游异常脱敏，因此 message 可直接展示。
 */
export function resolveChatError(payload?: ChatErrorPayload | null): string {
  const code = payload?.code?.trim();
  if (code && CODE_MESSAGES[code]) {
    return CODE_MESSAGES[code];
  }
  return payload?.message?.trim() || '生成失败';
}

/** 解析传输层失败（HTTP 状态码分流；401 由调用方交回全局登出） */
export function resolveTransportError(caught: unknown): string {
  if (caught instanceof SseStreamError) {
    if (caught.code === 429) {
      return CODE_MESSAGES.rate_limited ?? '请求过于频繁，请稍后重试';
    }
    if (caught.code === 403) {
      return '没有使用 AI 助手的权限';
    }
    if (caught.code === 503) {
      return 'AI 服务暂不可用，请稍后重试';
    }
  }
  return caught instanceof Error ? caught.message : 'AI 服务暂不可用';
}
