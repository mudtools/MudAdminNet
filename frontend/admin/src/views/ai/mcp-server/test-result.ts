import type { AiMcpServerProbeResult } from '@/api/ai/mcp-server/model';

type MessageTranslator = (
  key: string,
  params?: Record<string, unknown>,
) => string;

export function formatMcpProbeResult(
  result: AiMcpServerProbeResult,
  t: MessageTranslator,
): string {
  if (!result.connected) {
    return (
      result.errorMessage?.trim() || t('pages.ai.mcpServer.probeUnreachable')
    );
  }
  const notProvided = t('pages.ai.mcpServer.probeNotProvided');
  return t('pages.ai.mcpServer.probeSummary', {
    name: result.serverName?.trim() || notProvided,
    version: result.serverVersion?.trim() || notProvided,
    count: result.toolCount,
  });
}

/** 列表探针结果用弹窗展示；抽屉内使用同一文案内联展示。 */
export function showMcpProbeResult(
  result: AiMcpServerProbeResult,
  t: MessageTranslator,
) {
  if (result.connected) {
    window.modal.info({
      title: t('pages.ai.mcpServer.probeModalSuccess'),
      content: formatMcpProbeResult(result, t),
    });
    return;
  }
  window.modal.warning({
    title: t('pages.ai.mcpServer.probeModalFailed'),
    content: formatMcpProbeResult(result, t),
  });
}
