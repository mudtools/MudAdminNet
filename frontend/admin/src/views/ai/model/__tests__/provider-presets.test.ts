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
  missingVersionSegment,
  presetModelsOfType,
  PROVIDER_PRESETS,
  rerankEndpoint,
  slugifyModelKey,
} from '../provider-presets';

const MODEL_KEY_PATTERN = /^[a-z0-9][a-z0-9_-]*$/;
const MODEL_TYPES = ['Chat', 'Embedding', 'Rerank'];

const EMPTY_AUTO = { displayName: '', modelKey: '', modelName: '' };

function presetOf(key: string): ProviderPreset {
  const preset = PROVIDER_PRESETS.find((item) => item.key === key);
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

describe('供应商预设数据', () => {
  it('provider key 全局唯一且非空', () => {
    const keys = PROVIDER_PRESETS.map((preset) => preset.key);

    expect(keys.every((key) => key.trim().length > 0)).toBe(true);
    expect(new Set(keys).size).toBe(keys.length);
  });

  it('baseUrl 是 http(s) 绝对地址且不以 / 结尾', () => {
    for (const preset of PROVIDER_PRESETS) {
      expect(preset.baseUrl).toMatch(/^https?:\/\//);
      expect(preset.baseUrl.endsWith('/')).toBe(false);
    }
  });

  it('每个供应商的模型名非空且内部唯一', () => {
    for (const preset of PROVIDER_PRESETS) {
      const names = preset.models.map((model) => model.name);

      expect(names.every((name) => name.trim().length > 0)).toBe(true);
      expect(new Set(names).size).toBe(names.length);
    }
  });

  it('每个供应商的模型清单非空', () => {
    for (const preset of PROVIDER_PRESETS) {
      expect(preset.models.length).toBeGreaterThan(0);
    }
  });

  it('每个供应商都声明厂商图标且为合法 Iconify 名称', () => {
    for (const preset of PROVIDER_PRESETS) {
      // 图标走离线打包：名称需真实存在于本地图标集，否则界面只渲染空白
      expect(preset.icon).toMatch(/^[a-z0-9-]+:[a-z0-9-]+$/);
    }
  });

  it('只有本地推理（Ollama）允许空密钥', () => {
    const keyless = PROVIDER_PRESETS.filter(
      (preset) => !preset.requiresApiKey,
    ).map((preset) => preset.key);

    expect(keyless).toEqual(['ollama']);
  });

  it('每个模型都声明合法用途', () => {
    for (const preset of PROVIDER_PRESETS) {
      for (const model of preset.models) {
        expect(MODEL_TYPES).toContain(model.modelType);
      }
    }
  });

  it('Embedding 模板必须带正整数维度，其它类型不得带维度', () => {
    for (const preset of PROVIDER_PRESETS) {
      for (const model of preset.models) {
        if (model.modelType === 'Embedding') {
          expect(Number.isInteger(model.dimension)).toBe(true);
          expect(model.dimension).toBeGreaterThan(0);
        } else {
          expect(model.dimension).toBeUndefined();
        }
      }
    }
  });

  it('只有 Chat 模板可声明工具调用能力位', () => {
    for (const preset of PROVIDER_PRESETS) {
      for (const model of preset.models) {
        if (model.supportsTools) {
          expect(model.modelType).toBe('Chat');
        }
      }
    }
  });
});

describe('按用途取模板', () => {
  it('没有该用途模板的供应商返回空列表', () => {
    expect(presetModelsOfType(presetOf('deepseek'), 'Embedding')).toEqual([]);
    expect(presetModelsOfType(presetOf('deepseek'), 'Rerank')).toEqual([]);
  });

  it('同一供应商可同时提供多种用途模板', () => {
    const qwen = presetOf('qwen');

    expect(presetModelsOfType(qwen, 'Chat').length).toBeGreaterThan(0);
    expect(presetModelsOfType(qwen, 'Embedding').length).toBeGreaterThan(0);
    expect(presetModelsOfType(presetOf('siliconflow'), 'Rerank').length).toBe(
      1,
    );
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
    for (const preset of PROVIDER_PRESETS) {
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
      'pages.ai.model.providers.deepseek.label pages.ai.model.providers.deepseek.models.v4Pro',
    );
    expect(auto.modelKey).toBe('deepseek-v4-pro');
    expect(auto.modelName).toBe('deepseek-v4-pro');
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
        fallbackModelKey: 'chat-backup',
        modelType: 'Embedding',
      },
      siliconflow,
      model,
      EMPTY_AUTO,
    );

    expect(next.modelType).toBe('Rerank');
    expect(next.dimension).toBeNull();
    expect(next.fallbackModelKey).toBeNull();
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
    for (const preset of PROVIDER_PRESETS) {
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
