import type { ProviderModelPreset, ProviderPreset } from '../provider-presets';

import { describe, expect, it } from 'vitest';

import {
  applyProviderPreset,
  missingVersionSegment,
  PROVIDER_PRESETS,
  slugifyModelKey,
} from '../provider-presets';

const MODEL_KEY_PATTERN = /^[a-z0-9][a-z0-9_-]*$/;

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
});

describe('slugifyModelKey', () => {
  it('含斜杠与点号的模型名可转成合法标识', () => {
    expect(slugifyModelKey('Qwen/Qwen2.5-72B-Instruct')).toBe(
      'qwen-qwen2-5-72b-instruct',
    );
    expect(slugifyModelKey('deepseek-ai/DeepSeek-V3')).toBe(
      'deepseek-ai-deepseek-v3',
    );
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
  const emptyAuto = { displayName: '', modelKey: '' };

  it('空表单套用后填全端点/模型名/供应商并联动标识与展示名', () => {
    const { next, auto } = applyProviderPreset({}, deepseek, chat, emptyAuto);

    expect(next.baseUrl).toBe('https://api.deepseek.com/v1');
    expect(next.modelName).toBe('deepseek-v4-pro');
    expect(next.provider).toBe('deepseek');
    expect(next.modelKey).toBe('deepseek-v4-pro');
    expect(next.displayName).toBe(
      'pages.ai.model.providers.deepseek.label pages.ai.model.providers.deepseek.models.v4Pro',
    );
    expect(auto.modelKey).toBe('deepseek-v4-pro');
  });

  it('用户已手改 modelKey 时不被覆盖', () => {
    const current = { displayName: '', modelKey: 'my-gateway' };

    const { next, auto } = applyProviderPreset(
      current,
      deepseek,
      chat,
      emptyAuto,
    );

    expect(next.modelKey).toBe('my-gateway');
    expect(next.modelName).toBe('deepseek-v4-pro');
    expect(auto.modelKey).toBe('');
  });

  it('标识仍等于上次自动生成值时继续联动', () => {
    const lastAuto = { displayName: '', modelKey: 'deepseek-v4-pro' };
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
      emptyAuto,
    );
    expect(kept.next.timeoutSeconds).toBe(30);

    const applied = applyProviderPreset(
      { timeoutSeconds: 60 },
      ollama,
      model,
      emptyAuto,
    );
    expect(applied.next.timeoutSeconds).toBe(120);
  });

  it('不覆盖用户已填的展示名', () => {
    const current = { displayName: '生产环境主力模型' };

    const { next } = applyProviderPreset(current, deepseek, chat, emptyAuto);

    expect(next.displayName).toBe('生产环境主力模型');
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
