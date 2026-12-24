import { describe, expect, it } from 'vitest';

import {
  fromWorkflowArrayValue,
  readWorkflowParamMetas,
  toWorkflowArrayValue,
} from '../workflow-param-schema';

/** 与后端 AiNodeComponentRegistry 的 LLM 描述符同构的最小样本 */
const llmSchema = {
  additionalProperties: false,
  properties: {
    displayName: { maxLength: 64, type: 'string' },
    historyWindow: { maximum: 50, minimum: 0, type: 'integer' },
    modelKey: { description: '对话模型标识', type: 'string' },
    reasoningEffort: { enum: ['low', 'medium', 'high'], type: 'string' },
    structuredOutput: { type: 'object' },
    subAgentIds: { items: { type: 'string' }, maxItems: 16, type: 'array' },
    systemInstruction: { maxLength: 20_000, type: 'string' },
    temperature: { maximum: 2, minimum: 0, type: 'number' },
    topP: { maximum: 1, minimum: 0, type: 'number' },
    visualAttachments: { type: 'boolean' },
  },
  required: ['modelKey', 'systemInstruction'],
  type: 'object',
};

describe('readWorkflowParamMetas', () => {
  it('按声明顺序输出参数，并保持必填标记', () => {
    const metas = readWorkflowParamMetas(llmSchema);

    expect(metas.map((item) => item.key)).toEqual([
      'displayName',
      'historyWindow',
      'modelKey',
      'reasoningEffort',
      'structuredOutput',
      'subAgentIds',
      'systemInstruction',
      'temperature',
      'topP',
      'visualAttachments',
    ]);
    expect(metas.find((item) => item.key === 'modelKey')?.required).toBe(true);
    expect(
      metas.find((item) => item.key === 'systemInstruction')?.required,
    ).toBe(true);
    expect(metas.find((item) => item.key === 'temperature')?.required).toBe(
      false,
    );
  });

  it('识别类型、枚举、数值区间与数组元素类型', () => {
    const metas = readWorkflowParamMetas(llmSchema);

    expect(metas.find((item) => item.key === 'temperature')).toMatchObject({
      kind: 'number',
      maximum: 2,
      minimum: 0,
    });
    expect(metas.find((item) => item.key === 'historyWindow')).toMatchObject({
      kind: 'integer',
      maximum: 50,
      minimum: 0,
    });
    expect(metas.find((item) => item.key === 'reasoningEffort')).toMatchObject({
      enumOptions: [
        { label: 'low', value: 'low' },
        { label: 'medium', value: 'medium' },
        { label: 'high', value: 'high' },
      ],
      kind: 'string',
    });
    expect(metas.find((item) => item.key === 'subAgentIds')).toMatchObject({
      itemType: 'string',
      kind: 'array',
      maxItems: 16,
    });
    expect(metas.find((item) => item.key === 'structuredOutput')?.kind).toBe(
      'object',
    );
    expect(metas.find((item) => item.key === 'visualAttachments')?.kind).toBe(
      'boolean',
    );
  });

  it('超长字符串走多行输入，并保留后端说明', () => {
    const metas = readWorkflowParamMetas(llmSchema);

    expect(
      metas.find((item) => item.key === 'systemInstruction'),
    ).toMatchObject({ multiline: true });
    expect(metas.find((item) => item.key === 'displayName')).toMatchObject({
      multiline: false,
    });
    expect(metas.find((item) => item.key === 'modelKey')?.description).toBe(
      '对话模型标识',
    );
  });

  it('畸形 Schema 安全降级：未知类型按字符串、非法结构返回空表', () => {
    expect(
      readWorkflowParamMetas({
        properties: { weird: { type: 'future-type' }, loose: {} },
        required: 'not-an-array',
        type: 'object',
      }),
    ).toMatchObject([
      {
        key: 'weird',
        kind: 'string',
        required: false,
        enumOptions: [],
        multiline: false,
      },
      {
        key: 'loose',
        kind: 'string',
        required: false,
        enumOptions: [],
        multiline: false,
      },
    ]);
    expect(readWorkflowParamMetas(null)).toEqual([]);
    expect(
      readWorkflowParamMetas([] as unknown as Record<string, unknown>),
    ).toEqual([]);
  });
});

describe('标签数组转换', () => {
  it('整数数组丢弃非法片段而不是写入 NaN', () => {
    expect(
      toWorkflowArrayValue(['1', '2.9', 'abc', '', '3'], 'integer'),
    ).toEqual([1, 2, 3]);
    expect(toWorkflowArrayValue(['0.5', 'x'], 'number')).toEqual([0.5]);
    expect(toWorkflowArrayValue(['a', 'b'], 'string')).toEqual(['a', 'b']);
    expect(toWorkflowArrayValue([''], undefined)).toEqual([]);
  });

  it('回读时剔除 null/undefined', () => {
    expect(fromWorkflowArrayValue([1, 'a', null, undefined, ''])).toEqual([
      '1',
      'a',
    ]);
    expect(fromWorkflowArrayValue('not-array')).toEqual([]);
  });
});
