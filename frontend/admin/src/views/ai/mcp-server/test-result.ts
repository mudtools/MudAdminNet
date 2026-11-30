import type { AiMcpServerProbeResult } from '@/api/ai/mcp-server/model';

export function formatMcpProbeResult(result: AiMcpServerProbeResult): string {
  if (!result.connected) {
    return result.errorMessage?.trim() || '未能连接到 MCP 服务';
  }
  return [
    `服务名称：${result.serverName?.trim() || '未提供'}`,
    `服务版本：${result.serverVersion?.trim() || '未提供'}`,
    `工具数量：${result.toolCount}`,
  ].join('；');
}

/** 列表探针结果用弹窗展示；抽屉内使用同一文案内联展示。 */
export function showMcpProbeResult(result: AiMcpServerProbeResult) {
  if (result.connected) {
    window.modal.info({
      title: 'MCP 连接测试成功',
      content: formatMcpProbeResult(result),
    });
    return;
  }
  window.modal.warning({
    title: 'MCP 连接测试失败',
    content: formatMcpProbeResult(result),
  });
}
