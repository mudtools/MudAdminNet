import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  invalidateModelOptionsCache,
  loadModelOptions,
} from '../use-model-options';

const api = vi.hoisted(() => ({
  aiKnowledgeEmbeddingModels: vi.fn(),
  aiKnowledgeRerankModels: vi.fn(),
  aiKnowledgeVisionModels: vi.fn(),
  aiModelList: vi.fn(),
}));

vi.mock('@/api/ai/knowledge', () => ({
  aiKnowledgeEmbeddingModels: (...args: unknown[]) =>
    api.aiKnowledgeEmbeddingModels(...args),
  aiKnowledgeRerankModels: (...args: unknown[]) =>
    api.aiKnowledgeRerankModels(...args),
  aiKnowledgeVisionModels: (...args: unknown[]) =>
    api.aiKnowledgeVisionModels(...args),
}));

vi.mock('@/api/ai/model', () => ({
  aiModelList: (...args: unknown[]) => api.aiModelList(...args),
}));

const t = (key: string, params?: Record<string, unknown>) => {
  if (key === 'pages.ai.common.modelDisabled') {
    return '已停用';
  }
  if (key === 'pages.ai.common.modelDimension') {
    return `${String(params?.count)} 维`;
  }
  return key;
};

describe('use-model-options', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    invalidateModelOptionsCache();
  });

  it('知识库来源：映射停用与维度后缀', async () => {
    api.aiKnowledgeEmbeddingModels.mockResolvedValue([
      { enabled: false, dimension: 1536, displayName: 'BGE', modelKey: 'bge' },
      { enabled: true, dimension: null, displayName: 'M3E', modelKey: 'm3e' },
    ]);

    const options = await loadModelOptions('Embedding', 'knowledge', t);

    expect(options).toHaveLength(2);
    expect(options[0]).toEqual({
      dimension: 1536,
      disabled: true,
      label: 'BGE（bge） · 已停用 · 1536 维',
      value: 'bge',
    });
    expect(options[1]?.label).toBe('M3E（m3e）');
    expect(options[1]?.disabled).toBe(false);
  });

  it('系统来源：Chat 缺省 modelType 也视为 Chat，并过滤掉非 Chat', async () => {
    api.aiModelList.mockResolvedValue({
      rows: [
        { modelKey: 'c1', displayName: 'C1' },
        { modelKey: 'c2', displayName: 'C2', modelType: 'Chat' },
        { modelKey: 'e1', displayName: 'E1', modelType: 'Embedding' },
      ],
      total: 3,
    });

    const options = await loadModelOptions('Chat', 'system', t);

    expect(options.map((item) => item.value)).toEqual(['c1', 'c2']);
    expect(api.aiModelList).toHaveBeenCalledWith({
      pageNum: 1,
      pageSize: 200,
      status: '0',
    });
  });

  it('系统来源：Rerank / Vision 按类型与视觉能力过滤', async () => {
    api.aiModelList.mockResolvedValue({
      rows: [
        { modelKey: 'r1', displayName: 'R1', modelType: 'Rerank' },
        {
          modelKey: 'v1',
          displayName: 'V1',
          modelType: 'Chat',
          supportsVision: 'Y',
        },
        { modelKey: 'c1', displayName: 'C1', modelType: 'Chat' },
      ],
      total: 3,
    });

    const rerank = await loadModelOptions('Rerank', 'system', t);
    const vision = await loadModelOptions('Vision', 'system', t);

    expect(rerank.map((item) => item.value)).toEqual(['r1']);
    expect(vision.map((item) => item.value)).toEqual(['v1']);
  });

  it('系统来源短 TTL 缓存：Chat 与 Rerank 共用一次请求', async () => {
    api.aiModelList.mockResolvedValue({
      rows: [{ modelKey: 'c1', displayName: 'C1', modelType: 'Chat' }],
      total: 1,
    });

    await loadModelOptions('Chat', 'system', t);
    await loadModelOptions('Rerank', 'system', t);

    expect(api.aiModelList).toHaveBeenCalledTimes(1);
  });

  it('知识库域不支持 Chat 用途时抛错', async () => {
    await expect(loadModelOptions('Chat', 'knowledge', t)).rejects.toThrow(
      '知识库域不支持模型用途',
    );
  });
});
