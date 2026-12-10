import { describe, expect, it } from 'vitest';

import {
  createAiModelFormValues,
  isLocalEndpoint,
  normalizeAiModelFormValues,
  validateAiModelFormValues,
} from '../model';

describe('createAiModelFormValues', () => {
  it('新增默认值为 Chat 且运行参数留空', () => {
    const values = createAiModelFormValues();

    expect(values.modelType).toBe('Chat');
    expect(values.supportsTools).toBe('Y');
    expect(values.dimension).toBeNull();
    expect(values.temperature).toBeNull();
    expect(values.topP).toBeNull();
    expect(values.maxOutputTokens).toBeNull();
    expect(values.reasoningEffort).toBeNull();
    expect(values.reasoningOutput).toBeNull();
    expect(values.fallbackChain).toEqual([]);
  });
});

describe('normalizeAiModelFormValues', () => {
  it('切换为 Embedding 应清空 Chat 专属字段并保留维度', () => {
    const values = normalizeAiModelFormValues(
      {
        ...createAiModelFormValues(),
        dimension: 1024,
        fallbackChain: ['backup'],
        maxOutputTokens: 512,
        reasoningEffort: 'high',
        reasoningOutput: 'summary',
        supportsVision: 'Y',
        temperature: 0.7,
        topP: 0.9,
      },
      'Embedding',
    );

    expect(values.modelType).toBe('Embedding');
    expect(values.dimension).toBe(1024);
    expect(values.temperature).toBeNull();
    expect(values.topP).toBeNull();
    expect(values.maxOutputTokens).toBeNull();
    expect(values.reasoningEffort).toBeNull();
    expect(values.reasoningOutput).toBeNull();
    expect(values.fallbackChain).toEqual([]);
    expect(values.supportsTools).toBe('N');
    expect(values.supportsVision).toBe('N');
  });

  it('切换为 Rerank 应清空维度', () => {
    const values = normalizeAiModelFormValues(
      { ...createAiModelFormValues(), dimension: 1024 },
      'Rerank',
    );

    expect(values.dimension).toBeNull();
  });

  it('切换回 Chat 应清空维度但保留降级链', () => {
    const values = normalizeAiModelFormValues(
      {
        ...createAiModelFormValues(),
        dimension: 1024,
        fallbackChain: ['backup-a', 'backup-b'],
        modelType: 'Embedding',
      },
      'Chat',
    );

    expect(values.dimension).toBeNull();
    expect(values.fallbackChain).toEqual(['backup-a', 'backup-b']);
  });
});

describe('validateAiModelFormValues', () => {
  it('合法的 Chat 配置不应报错', () => {
    const errors = validateAiModelFormValues({
      ...createAiModelFormValues(),
      temperature: 0.7,
      topP: 0.9,
      maxOutputTokens: 512,
    });

    expect(errors).toEqual({});
  });

  it('Embedding 缺维度应报错', () => {
    const errors = validateAiModelFormValues({
      ...createAiModelFormValues(),
      modelType: 'Embedding',
      dimension: null,
    });

    expect(errors.dimension).toBeTruthy();
  });

  it('非 Embedding 配置维度应报错', () => {
    const errors = validateAiModelFormValues({
      ...createAiModelFormValues(),
      dimension: 1024,
    });

    expect(errors.dimension).toBeTruthy();
  });

  it('Chat 采样参数越界应报错', () => {
    const errors = validateAiModelFormValues({
      ...createAiModelFormValues(),
      temperature: 2.1,
      topP: 1.2,
      maxOutputTokens: 0,
    });

    expect(errors.temperature).toBeTruthy();
    expect(errors.topP).toBeTruthy();
    expect(errors.maxOutputTokens).toBeTruthy();
  });
});

describe('isLocalEndpoint', () => {
  it('回环、私网、单标签主机名与 .local 视为本地', () => {
    expect(isLocalEndpoint('http://localhost:11434/v1')).toBe(true);
    expect(isLocalEndpoint('http://127.0.0.1:8000/v1')).toBe(true);
    expect(isLocalEndpoint('http://[::1]:8080/v1')).toBe(true);
    expect(isLocalEndpoint('http://192.168.1.10:11434/v1')).toBe(true);
    expect(isLocalEndpoint('http://10.0.0.8/v1')).toBe(true);
    expect(isLocalEndpoint('http://172.20.0.3/v1')).toBe(true);
    expect(isLocalEndpoint('http://ollama:11434/v1')).toBe(true);
    expect(isLocalEndpoint('http://gateway.local/v1')).toBe(true);
  });

  it('公网域名与非法地址不视为本地', () => {
    expect(isLocalEndpoint('https://api.deepseek.com/v1')).toBe(false);
    expect(isLocalEndpoint('https://172.32.0.1/v1')).toBe(false);
    expect(isLocalEndpoint('not-a-url')).toBe(false);
    expect(isLocalEndpoint('')).toBe(false);
    expect(isLocalEndpoint(undefined)).toBe(false);
  });
});
