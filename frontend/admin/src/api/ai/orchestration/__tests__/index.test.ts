import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  aiAgentTemplateApply,
  aiAgentTemplatePreview,
  aiAgentTemplates,
  aiOrchestrationCompile,
  aiOrchestrationComponents,
} from '../index';

const { get, post } = vi.hoisted(() => ({
  get: vi.fn(),
  post: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: {
    http: {
      get,
      post,
    },
  },
}));

describe('智能体编排 API', () => {
  beforeEach(() => {
    get.mockReset();
    post.mockReset();
  });

  it('读取组件描述符清单', async () => {
    await aiOrchestrationComponents();

    expect(get).toHaveBeenCalledWith('/ai/orchestration/components');
  });

  it('提交 DSL 编译并回传节点级问题', async () => {
    const dsl = { schemaVersion: 1, nodes: [], edges: [] };
    await aiOrchestrationCompile(dsl);

    expect(post).toHaveBeenCalledWith('/ai/orchestration/compile', { dsl });
  });

  it('拉取模板库（可带画布分类筛选）', async () => {
    await aiAgentTemplates('research');

    expect(get).toHaveBeenCalledWith('/ai/orchestration/templates', {
      params: { canvasCategory: 'research' },
    });
  });

  it('预览指定模板', async () => {
    await aiAgentTemplatePreview('deep-research');

    expect(get).toHaveBeenCalledWith(
      '/ai/orchestration/templates/deep-research',
    );
  });

  it('套用模板返回草稿预填载荷', async () => {
    await aiAgentTemplateApply('deep-research', { name: '研究助手' });

    expect(post).toHaveBeenCalledWith(
      '/ai/orchestration/templates/deep-research/apply',
      { name: '研究助手' },
    );
  });
});
