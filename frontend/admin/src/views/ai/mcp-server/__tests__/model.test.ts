import type { AiMcpServer } from '@/api/ai/mcp-server/model';

import { describe, expect, it } from 'vitest';

import {
  buildAiMcpProbePayload,
  buildAiMcpServerDeletePayload,
  buildAiMcpServerPayload,
  buildAiMcpServerStatusPayload,
  createAiMcpServerFormValues,
  normalizeAiMcpHeaderRows,
  toAiMcpServerFormValues,
  validateAiMcpEndpoint,
} from '../model';

const record: AiMcpServer = {
  id: '1761400000000020001',
  name: 'docs',
  endpoint: 'https://example.com/mcp',
  description: null,
  status: '0',
  headerNames: ['Authorization', 'X-Tenant'],
  version: 4,
};

describe('MCP 服务表单转换', () => {
  it('加载详情只保留请求头名称，绝不生成请求头明文字段', () => {
    const values = toAiMcpServerFormValues(record);

    expect(values).toMatchObject({
      id: '1761400000000020001',
      existingHeaderNames: ['Authorization', 'X-Tenant'],
      headerRows: [],
      clearHeaders: false,
      version: 4,
    });
    expect(values).not.toHaveProperty('headers');
    expect(JSON.stringify(values)).not.toContain('saved-secret');
  });

  it('编辑时未填写且未清空，提交 null 请求头以保持原值', () => {
    const payload = buildAiMcpServerPayload(toAiMcpServerFormValues(record));

    expect(payload).toEqual({
      id: '1761400000000020001',
      name: 'docs',
      endpoint: 'https://example.com/mcp',
      transportType: 'auto',
      command: null,
      arguments: [],
      environment: null,
      description: null,
      status: '0',
      headers: null,
      clearHeaders: false,
      enabledTools: [],
      version: 4,
    });
  });

  it('新填写的请求头整体替换，并保留用户输入的请求头值', () => {
    const values = toAiMcpServerFormValues(record);
    values.headerRows = [
      { key: '', value: '' },
      { key: ' Authorization ', value: '  Bearer new-token  ' },
      { key: 'X-Tenant', value: 'tenant-2' },
    ];

    expect(buildAiMcpServerPayload(values)).toMatchObject({
      headers: {
        Authorization: '  Bearer new-token  ',
        'X-Tenant': 'tenant-2',
      },
      clearHeaders: false,
    });
  });

  it('显式清空时不发送请求头字典', () => {
    const values = toAiMcpServerFormValues(record);
    values.clearHeaders = true;

    expect(buildAiMcpServerPayload(values)).toMatchObject({
      headers: null,
      clearHeaders: true,
    });
  });

  it('拒绝同时清空与填写请求头', () => {
    const values = toAiMcpServerFormValues(record);
    values.clearHeaders = true;
    values.headerRows = [{ key: 'Authorization', value: 'Bearer new-token' }];

    expect(() => buildAiMcpServerPayload(values)).toThrow(
      'pages.ai.mcpServer.headerConflict',
    );
  });

  it('新增空表单不携带主键与版本', () => {
    expect(buildAiMcpServerPayload(createAiMcpServerFormValues())).toEqual({
      name: '',
      endpoint: '',
      transportType: 'auto',
      command: null,
      arguments: [],
      environment: null,
      description: null,
      status: '0',
      headers: null,
      clearHeaders: false,
      enabledTools: [],
    });
  });

  it('探针只包含端点、传输配置与当前输入请求头，不携带服务 ID 或版本', () => {
    const values = toAiMcpServerFormValues(record);
    values.headerRows = [{ key: 'Authorization', value: 'Bearer new-token' }];

    const payload = buildAiMcpProbePayload(values);

    expect(payload).toEqual({
      endpoint: 'https://example.com/mcp',
      transportType: 'auto',
      command: null,
      arguments: [],
      environment: null,
      headers: { Authorization: 'Bearer new-token' },
    });
    expect(Object.keys(payload).sort()).toEqual([
      'arguments',
      'command',
      'endpoint',
      'environment',
      'headers',
      'transportType',
    ]);
  });
});

describe('MCP 请求头与删除转换', () => {
  it('忽略空白行，并对 __proto__ 等合法名称生成安全字典', () => {
    const headers = normalizeAiMcpHeaderRows([
      { key: ' ', value: '' },
      { key: '__proto__', value: 'safe-value' },
    ]);

    expect(headers).toEqual(Object.fromEntries([['__proto__', 'safe-value']]));
    expect(Object.hasOwn(headers ?? {}, '__proto__')).toBe(true);
  });

  it.each([
    {
      rows: [{ key: 'Bad Name', value: 'value' }],
      message: 'pages.ai.mcpServer.headerNameInvalid',
    },
    {
      rows: [
        { key: 'Authorization', value: 'first' },
        { key: 'authorization', value: 'second' },
      ],
      message: 'pages.ai.mcpServer.headerNameDuplicate',
    },
    {
      rows: [{ key: 'Authorization', value: 'value\ninjected' }],
      message: 'pages.ai.mcpServer.headerValueInvalid',
    },
  ])('拒绝非法请求头：$message', ({ rows, message }) => {
    expect(() => normalizeAiMcpHeaderRows(rows)).toThrow(message);
  });

  it('启停提交字符串 ID、目标状态和当前版本', () => {
    expect(buildAiMcpServerStatusPayload(record, '1')).toEqual({
      id: '1761400000000020001',
      status: '1',
      version: 4,
    });
  });

  it('删除时按原顺序保留字符串 ID 与版本', () => {
    expect(
      buildAiMcpServerDeletePayload([
        record,
        { id: '1761400000000020002', version: 9 },
      ]),
    ).toEqual({
      ids: ['1761400000000020001', '1761400000000020002'],
      versions: [4, 9],
    });
  });

  it('删除记录缺失版本时拒绝发起请求', () => {
    expect(() =>
      buildAiMcpServerDeletePayload([{ id: record.id, version: null }]),
    ).toThrow('pages.ai.mcpServer.versionMissing');
  });
});

describe('MCP 端点校验', () => {
  it.each([
    ['', 'pages.ai.mcpServer.endpointRequired'],
    ['example.com/mcp', 'pages.ai.mcpServer.endpointInvalid'],
    ['ftp://example.com/mcp', 'pages.ai.mcpServer.endpointProtocol'],
  ])('拒绝非法端点 %s', (endpoint, message) => {
    expect(validateAiMcpEndpoint(endpoint)).toBe(message);
  });

  it('接受 HTTP 与 HTTPS 绝对地址', () => {
    expect(validateAiMcpEndpoint('https://example.com/mcp')).toBeUndefined();
    expect(validateAiMcpEndpoint('http://localhost:3000/mcp')).toBeUndefined();
  });
});
