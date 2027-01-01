/**
 * 旧「AI 管理」目录下的运营页拆分到「AI 运营」（路径前缀 `/ai-ops`）后的兼容重定向表。
 * 配置页继续使用原 `/ai/**` 地址，无需映射。
 */
const LEGACY_AI_OPS_REDIRECTS: Readonly<Record<string, string>> = {
  '/ai/auto-task': '/ai-ops/auto-task',
  '/ai/agent-run': '/ai-ops/run-records',
  '/ai/eval': '/ai-ops/eval',
  '/ai/quota': '/ai-ops/quota',
  '/ai/usage': '/ai-ops/usage',
};

/** 返回旧运营页地址对应的新地址；不是旧运营页时返回 null。 */
export function resolveLegacyAiOpsRedirect(path: string): null | string {
  return LEGACY_AI_OPS_REDIRECTS[path] ?? null;
}
