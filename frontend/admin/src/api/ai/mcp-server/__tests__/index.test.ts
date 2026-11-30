import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  aiMcpServerAdd,
  aiMcpServerInfo,
  aiMcpServerList,
  aiMcpServerProbe,
  aiMcpServerRemove,
  aiMcpServerUpdate,
} from '../index';

const { del, get, post, postWithMsg, put } = vi.hoisted(() => ({
  del: vi.fn(),
  get: vi.fn(),
  post: vi.fn(),
  postWithMsg: vi.fn(),
  put: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: {
    http: {
      deleteWithMsg: del,
      get,
      post,
      postWithMsg,
      putWithMsg: put,
    },
  },
}));

beforeEach(() => {
  vi.clearAllMocks();
});

describe('MCP 服务接口', () => {
  it('列表请求保留名称、状态与分页参数', async () => {
    const params = {
      name: 'docs',
      pageNum: 2,
      pageSize: 20,
      status: '0' as const,
    };

    await aiMcpServerList(params);

    expect(get).toHaveBeenCalledWith('/ai/mcp-server/list', { params });
  });

  it('详情请求按字符串主键定位服务', async () => {
    await aiMcpServerInfo('1761400000000020001');

    expect(get).toHaveBeenCalledWith('/ai/mcp-server/1761400000000020001');
  });

  it('新增与修改均写入根路径', async () => {
    const payload = {
      description: null,
      endpoint: 'https://example.com/mcp',
      headers: null,
      clearHeaders: false,
      name: 'docs',
      status: '0' as const,
    };

    await aiMcpServerAdd(payload);
    await aiMcpServerUpdate({
      ...payload,
      id: '1761400000000020001',
      version: 2,
    });

    expect(postWithMsg).toHaveBeenCalledWith('/ai/mcp-server', payload);
    expect(put).toHaveBeenCalledWith('/ai/mcp-server', {
      ...payload,
      id: '1761400000000020001',
      version: 2,
    });
  });

  it('删除路径保留字符串 ID，并且请求体只含版本数组', async () => {
    await aiMcpServerRemove({
      ids: ['1761400000000020001', '1761400000000020002'],
      versions: [3, 7],
    });

    expect(del).toHaveBeenCalledWith(
      '/ai/mcp-server/1761400000000020001,1761400000000020002',
      { versions: [3, 7] },
    );
  });

  it('探针只发送端点与当前填写的请求头，并放宽超时', async () => {
    const payload = {
      endpoint: 'https://example.com/mcp',
      headers: { Authorization: 'Bearer new-token' },
    };
    post.mockResolvedValue({
      connected: true,
      serverName: 'docs',
      serverVersion: '1.0.0',
      toolCount: 2,
    });

    await expect(aiMcpServerProbe(payload)).resolves.toMatchObject({
      connected: true,
      toolCount: 2,
    });

    expect(post).toHaveBeenCalledWith('/ai/mcp-server/probe', payload, {
      timeout: 65_000,
    });
  });
});
