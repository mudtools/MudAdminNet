import { beforeEach, describe, expect, it, vi } from 'vitest';

import { formatMcpProbeResult, showMcpProbeResult } from '../test-result';

const modal = vi.hoisted(() => ({
  info: vi.fn(),
  warning: vi.fn(),
}));

const messages: Record<string, string> = {
  'pages.ai.mcpServer.probeModalFailed': 'MCP 连接测试失败',
  'pages.ai.mcpServer.probeModalSuccess': 'MCP 连接测试成功',
  'pages.ai.mcpServer.probeNotProvided': '未提供',
  'pages.ai.mcpServer.probeSummary':
    '服务名称：{name}；服务版本：{version}；工具数量：{count}',
  'pages.ai.mcpServer.probeUnreachable': '未能连接到 MCP 服务',
};

/** 用固定词条模拟 vue-i18n，验证文案拼装与占位符替换。 */
function t(key: string, params: Record<string, unknown> = {}) {
  return Object.entries(params).reduce(
    (text, [name, value]) => text.replaceAll(`{${name}}`, String(value)),
    messages[key] ?? key,
  );
}

beforeEach(() => {
  vi.clearAllMocks();
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: modal,
  });
});

describe('MCP 连接测试结果', () => {
  it('成功时展示服务名称、版本与工具数量', () => {
    expect(
      formatMcpProbeResult(
        {
          connected: true,
          serverName: 'docs',
          serverVersion: '1.2.0',
          toolCount: 6,
        },
        t,
      ),
    ).toBe('服务名称：docs；服务版本：1.2.0；工具数量：6');

    showMcpProbeResult(
      {
        connected: true,
        serverName: 'docs',
        serverVersion: '1.2.0',
        toolCount: 6,
      },
      t,
    );

    expect(modal.info).toHaveBeenCalledWith(
      expect.objectContaining({ title: 'MCP 连接测试成功' }),
    );
    expect(modal.warning).not.toHaveBeenCalled();
  });

  it('失败时展示后端错误并兜底空错误', () => {
    expect(
      formatMcpProbeResult(
        {
          connected: false,
          errorMessage: '连接被拒绝',
          toolCount: 0,
        },
        t,
      ),
    ).toBe('连接被拒绝');
    expect(
      formatMcpProbeResult(
        {
          connected: false,
          errorMessage: null,
          toolCount: 0,
        },
        t,
      ),
    ).toBe('未能连接到 MCP 服务');
  });
});
