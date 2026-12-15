import type { AiProviderModelPreset } from '@/api/ai/model/model';

import type { AiModelFormValues } from '../model';
import type { ProviderModelPreset, ProviderPreset } from '../provider-presets';

import { describe, expect, it } from 'vitest';

import {
  createAiModelFormValues,
  normalizeAiModelFormValues,
  validateAiModelFormValues,
} from '../model';
import {
  applyProviderPreset,
  findProviderMeta,
  groupProviderPresets,
  hasPresetForType,
  missingVersionSegment,
  presetModelsOfType,
  PROVIDER_KEYS,
  rerankEndpoint,
  slugifyModelKey,
} from '../provider-presets';

const MODEL_KEY_PATTERN = /^[a-z0-9][a-z0-9_-]*$/;
const EMPTY_AUTO = { displayName: '', modelKey: '', modelName: '' };

/** 构造后端预设行（与 sys_ai_provider_model_preset 种子同口径） */
function row(
  provider: string,
  modelType: AiProviderModelPreset['modelType'],
  modelName: string,
  sort: number,
  extra?: Partial<AiProviderModelPreset>,
): AiProviderModelPreset {
  return {
    provider,
    modelType,
    modelName,
    sort,
    ...extra,
  };
}

const FIXTURE_ROWS: AiProviderModelPreset[] = [
  row('deepseek', 'Chat', 'deepseek-v4-pro', 1, {
    baseUrl: 'https://api.deepseek.com/v1',
    docsUrl: 'https://api-docs.deepseek.com',
  }),
  row('deepseek', 'Chat', 'deepseek-flash', 2, {
    baseUrl: 'https://api.deepseek.com/v1',
    docsUrl: 'https://api-docs.deepseek.com',
  }),
  row('qwen', 'Chat', 'qwen4-max', 1, {
    baseUrl: 'https://dashscope.aliyuncs.com/compatible-mode/v1',
  }),
  row('qwen', 'Embedding', 'text-embedding-v4', 2, {
    baseUrl: 'https://dashscope.aliyuncs.com/compatible-mode/v1',
    dimension: 1024,
  }),
  row('siliconflow', 'Rerank', 'BAAI/bge-reranker-v2-m3', 1, {
    baseUrl: 'https://api.siliconflow.cn/v1',
  }),
  row('ollama', 'Chat', 'qwen3:8b', 1, {
    baseUrl: 'http://localhost:11434/v1',
  }),
  row('ollama', 'Embedding', 'nomic-embed-text', 2, {
    baseUrl: 'http://localhost:11434/v1',
    dimension: 768,
  }),
];

function grouped(): ProviderPreset[] {
  return groupProviderPresets(FIXTURE_ROWS);
}

function presetOf(key: string): ProviderPreset {
  const preset = grouped().find((item) => item.key === key);
  if (!preset) {
    throw new Error(`缺少供应商预设：${key}`);
  }
  return preset;
}

function modelAt(preset: ProviderPreset, index = 0): ProviderModelPreset {
  const model = preset.models[index];
  if (!model) {
    throw new Error(`预设 ${preset.key} 缺少第 ${index} 个模型`);
  }
  return model;
}

function firstModelOfType(preset: ProviderPreset, modelType: string) {
  const model = preset.models.find((item) => item.modelType === modelType);
  if (!model) {
    throw new Error(`预设 ${preset.key} 缺少 ${modelType} 模型`);
  }
  return model;
}

describe('供应商展示元数据', () => {
  it('provider key 全局唯一且非空', () => {
    expect(PROVIDER_KEYS.every((key) => key.trim().length > 0)).toBe(true);
    expect(new Set(PROVIDER_KEYS).size).toBe(PROVIDER_KEYS.length);
  });

  it('每个供应商都声明合法的厂商名与图标', () => {
    for (const key of PROVIDER_KEYS) {
      const meta = findProviderMeta(key);
      expect(meta, key).toBeDefined();
      expect(meta?.labelKey).toMatch(/^pages\.ai\.model\.providers\./);
      // 图标走离线打包：名称需真实存在于本地图标集，否则界面只渲染空白
      expect(meta?.icon).toMatch(/^[a-z0-9-]+:[a-z0-9-]+$/);
    }
  });

  it('未知供应商标识返回 undefined（UI 用语义图标兜底）', () => {
    expect(findProviderMeta('my-gateway')).toBeUndefined();
    expect(findProviderMeta(undefined)).toBeUndefined();
  });

  it('本地推理（Ollama）带建议超时', () => {
    expect(findProviderMeta('ollama')?.timeoutSeconds).toBe(120);
  });
});

describe('groupProviderPresets', () => {
  it('按 sort 聚合为供应商并保留后端顺序', () => {
    const presets = grouped();

    expect(presets.map((preset) => preset.key)).toEqual([
      'deepseek',
      'qwen',
      'siliconflow',
      'ollama',
    ]);
    expect(presetOf('deepseek').models.map((model) => model.name)).toEqual([
      'deepseek-v4-pro',
      'deepseek-flash',
    ]);
  });

  it('合并展示元数据与端点/文档，模型行映射维度与工具位', () => {
    const deepseek = presetOf('deepseek');
    expect(deepseek.labelKey).toBe('pages.ai.model.providers.deepseek.label');
    expect(deepseek.icon).toBe('simple-icons:deepseek');
    expect(deepseek.baseUrl).toBe('https://api.deepseek.com/v1');
    expect(deepseek.docsUrl).toBe('https://api-docs.deepseek.com');

    const qwenEmbedding = presetOf('qwen').models.find(
      (model) => model.modelType === 'Embedding',
    );
    expect(qwenEmbedding?.dimension).toBe(1024);
    expect(qwenEmbedding?.supportsTools).toBeUndefined();

    expect(presetOf('ollama').timeoutSeconds).toBe(120);
  });

  it('忽略空模型名行（后端实体已约束，这里只做防御）', () => {
    const presets = groupProviderPresets([
      ...FIXTURE_ROWS,
      row('deepseek', 'Chat', '   ', 3),
    ]);

    expect(
      presets.find((preset) => preset.key === 'deepseek')?.models,
    ).toHaveLength(2);
  });

  it('预设行缺端点时不写入 baseUrl（由用户填写）', () => {
    const presets = groupProviderPresets([
      row('my-gateway', 'Chat', 'custom-model', 1),
    ]);

    expect(presets[0]?.baseUrl).toBeUndefined();
  });

  it('未知供应商使用兜底展示名与语义图标', () => {
    const presets = groupProviderPresets([
      row('my-gateway', 'Chat', 'custom-model', 1),
    ]);

    expect(presets[0]?.key).toBe('my-gateway');
    expect(presets[0]?.labelKey).toBe('my-gateway');
    expect(presets[0]?.icon).toBe('lucide:box');
  });

  it('Chat 行可声明 supportsTools=Y', () => {
    const presets = groupProviderPresets([
      row('qwen', 'Chat', 'qwen-tool', 1, { supportsTools: true }),
    ]);

    expect(presets[0]?.models[0]?.supportsTools).toBe('Y');
  });
});

describe('按用途取模板', () => {
  it('没有该用途模板的供应商返回空列表', () => {
    expect(presetModelsOfType(presetOf('deepseek'), 'Embedding')).toEqual([]);
    expect(presetModelsOfType(presetOf('deepseek'), 'Rerank')).toEqual([]);
  });

  it('hasPresetForType 与用途过滤一致', () => {
    expect(hasPresetForType(presetOf('qwen'), 'Embedding')).toBe(true);
    expect(hasPresetForType(presetOf('siliconflow'), 'Chat')).toBe(false);
  });
});

describe('slugifyModelKey', () => {
  it('含斜杠与点号的模型名可转成合法标识', () => {
    expect(slugifyModelKey('Qwen/Qwen2.5-72B-Instruct')).toBe(
      'qwen-qwen2-5-72b-instruct',
    );
    expect(slugifyModelKey('deepseek-ai/DeepSeek-V3')).toBe(
      'deepseek-ai-deepseek-v3',
    );
    expect(slugifyModelKey('BAAI/bge-m3')).toBe('baai-bge-m3');
  });

  it('结果满足后端 modelKey 规则且不超过 50 字符', () => {
    for (const preset of grouped()) {
      for (const model of preset.models) {
        const key = slugifyModelKey(model.name);
        expect(key.length).toBeLessThanOrEqual(50);
        expect(MODEL_KEY_PATTERN.test(key)).toBe(true);
      }
    }
  });
});

describe('applyProviderPreset', () => {
  const deepseek = presetOf('deepseek');
  const chat = modelAt(deepseek);

  it('空表单套用后填全端点/模型名/供应商并联动标识与展示名', () => {
    const { next, auto } = applyProviderPreset({}, deepseek, chat, EMPTY_AUTO);

    expect(next.baseUrl).toBe('https://api.deepseek.com/v1');
    expect(next.modelName).toBe('deepseek-v4-pro');
    expect(next.provider).toBe('deepseek');
    expect(next.modelType).toBe('Chat');
    expect(next.modelKey).toBe('deepseek-v4-pro');
    expect(next.displayName).toBe(
      'pages.ai.model.providers.deepseek.label deepseek-v4-pro',
    );
    expect(auto.modelKey).toBe('deepseek-v4-pro');
    expect(auto.modelName).toBe('deepseek-v4-pro');
  });

  it('模板未给端点时保留用户已填端点', () => {
    const gateway = { ...deepseek, baseUrl: undefined };

    const { next } = applyProviderPreset(
      { baseUrl: 'https://my-gateway.internal/v1' },
      gateway,
      chat,
      EMPTY_AUTO,
    );

    expect(next.baseUrl).toBe('https://my-gateway.internal/v1');
  });

  it('模板给了端点时以模板为准（覆盖旧端点）', () => {
    const { next } = applyProviderPreset(
      { baseUrl: 'https://old.example.com/v1' },
      deepseek,
      chat,
      EMPTY_AUTO,
    );

    expect(next.baseUrl).toBe('https://api.deepseek.com/v1');
  });

  it('套用 Embedding 模板应切换用途并写入维度', () => {
    const qwen = presetOf('qwen');
    const model = firstModelOfType(qwen, 'Embedding');

    const { next } = applyProviderPreset(
      { modelType: 'Chat', temperature: 0.7 },
      qwen,
      model,
      EMPTY_AUTO,
    );

    expect(next.modelType).toBe('Embedding');
    expect(next.dimension).toBe(1024);
    expect(next.modelName).toBe('text-embedding-v4');
    expect(next.temperature).toBeNull();
    expect(next.supportsTools).toBe('N');
  });

  it('套用 Rerank 模板应清空维度与降级链', () => {
    const siliconflow = presetOf('siliconflow');
    const model = firstModelOfType(siliconflow, 'Rerank');

    const { next } = applyProviderPreset(
      {
        dimension: 1024,
        fallbackChain: ['chat-backup'],
        modelType: 'Embedding',
      },
      siliconflow,
      model,
      EMPTY_AUTO,
    );

    expect(next.modelType).toBe('Rerank');
    expect(next.dimension).toBeNull();
    expect(next.fallbackChain).toEqual([]);
    expect(next.modelName).toBe('BAAI/bge-reranker-v2-m3');
  });

  it('用户已手改 modelKey 时不被覆盖', () => {
    const current = { displayName: '', modelKey: 'my-gateway' };

    const { next, auto } = applyProviderPreset(
      current,
      deepseek,
      chat,
      EMPTY_AUTO,
    );

    expect(next.modelKey).toBe('my-gateway');
    expect(next.modelName).toBe('deepseek-v4-pro');
    expect(auto.modelKey).toBe('');
  });

  it('标识仍等于上次自动生成值时继续联动', () => {
    const lastAuto = {
      displayName: '',
      modelKey: 'deepseek-v4-pro',
      modelName: '',
    };
    const current = { modelKey: 'deepseek-v4-pro' };

    const { next } = applyProviderPreset(
      current,
      deepseek,
      modelAt(deepseek, 1),
      lastAuto,
    );

    expect(next.modelKey).toBe('deepseek-flash');
  });

  it('用户改过 timeoutSeconds 时不被预设改写', () => {
    const ollama = presetOf('ollama');
    const model = modelAt(ollama);

    const kept = applyProviderPreset(
      { timeoutSeconds: 30 },
      ollama,
      model,
      EMPTY_AUTO,
    );
    expect(kept.next.timeoutSeconds).toBe(30);

    const applied = applyProviderPreset(
      { timeoutSeconds: 60 },
      ollama,
      model,
      EMPTY_AUTO,
    );
    expect(applied.next.timeoutSeconds).toBe(120);
  });

  it('不覆盖用户已填的展示名', () => {
    const current = { displayName: '生产环境主力模型' };

    const { next } = applyProviderPreset(current, deepseek, chat, EMPTY_AUTO);

    expect(next.displayName).toBe('生产环境主力模型');
  });

  it('任一模板套用 + 归一化后都应通过表单校验', () => {
    for (const preset of grouped()) {
      for (const model of preset.models) {
        const { next } = applyProviderPreset({}, preset, model, EMPTY_AUTO);
        const normalized = normalizeAiModelFormValues(
          { ...createAiModelFormValues(), ...next } as AiModelFormValues,
          model.modelType,
        );

        expect(validateAiModelFormValues(normalized)).toEqual({});
      }
    }
  });
});

describe('missingVersionSegment', () => {
  it('公网端点缺版本段时提示', () => {
    expect(missingVersionSegment('https://api.deepseek.com')).toBe(true);
    expect(missingVersionSegment('https://api.deepseek.com/v1')).toBe(false);
  });

  it('本地端点不做提示', () => {
    expect(missingVersionSegment('http://localhost:11434')).toBe(false);
  });
});

describe('rerankEndpoint', () => {
  it('缺省补 /rerank，已带则不重复追加', () => {
    expect(rerankEndpoint('https://api.siliconflow.cn/v1')).toBe(
      'https://api.siliconflow.cn/v1/rerank',
    );
    expect(rerankEndpoint('https://api.siliconflow.cn/v1/rerank')).toBe(
      'https://api.siliconflow.cn/v1/rerank',
    );
    expect(rerankEndpoint('https://api.siliconflow.cn/v1/')).toBe(
      'https://api.siliconflow.cn/v1/rerank',
    );
  });

  it('空端点返回空串', () => {
    expect(rerankEndpoint('')).toBe('');
    expect(rerankEndpoint(undefined)).toBe('');
  });
});
