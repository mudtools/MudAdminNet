import type { AiKnowledge, AiKnowledgePayload } from '@/api/ai/knowledge/model';

import { describe, expect, it } from 'vitest';

import { KNOWLEDGE_FIELDS } from '../../knowledge-form/fields';
import {
  buildPayload,
  collectChanges,
  countByArea,
  createDefaults,
  fieldFocusGroup,
  fromRecord,
  knowledgeFieldKeys,
  readCountValue,
  restoreArea,
  sameValue,
} from '../../knowledge-form/model';

const t = (key: string) => key;

function makeRecord(overrides: Partial<AiKnowledge> = {}): AiKnowledge {
  return {
    chunkOverlapChars: null,
    chunkOverlapPercent: null,
    chunkTargetChars: null,
    chunkingPreset: null,
    defaultOcrMode: null,
    description: null,
    documentCount: 3,
    embeddingModelKey: 'embedding',
    id: '1',
    metadataSchemaJson: null,
    name: '原知识库',
    parentChild: null,
    rankFeatureEnabled: false,
    claimFilterEnabled: null,
    rerankModelKey: null,
    vectorOnly: null,
    vectorSimilarityWeight: null,
    visualModelKey: null,
    ...overrides,
  } as AiKnowledge;
}

describe('知识库字段描述表', () => {
  it('字段键集合与 AiKnowledgePayload 完全一致且无重复', () => {
    type PayloadKey = keyof AiKnowledgePayload;
    type FieldKey = (typeof KNOWLEDGE_FIELDS)[number]['key'];
    // 编译期双向包含断言：接口新增字段而描述表漏配会直接类型报错
    const aligned: [PayloadKey] extends [FieldKey]
      ? [FieldKey] extends [PayloadKey]
        ? true
        : never
      : never = true;
    expect(aligned).toBe(true);

    const keys = knowledgeFieldKeys();
    expect(keys).toHaveLength(17);
    expect(new Set(keys).size).toBe(keys.length);
  });

  it('默认值口径与既有表单一致', () => {
    expect(createDefaults()).toEqual({
      autoQuestions: null,
      chunkOverlapChars: null,
      chunkOverlapPercent: null,
      chunkTargetChars: null,
      chunkingPreset: null,
      claimFilterEnabled: null,
      defaultOcrMode: null,
      description: null,
      embeddingModelKey: '',
      metadataSchemaJson: null,
      name: '',
      parentChild: null,
      rankFeatureEnabled: false,
      rerankModelKey: null,
      vectorOnly: null,
      vectorSimilarityWeight: null,
      visualModelKey: null,
    });
  });

  it('编辑态回填：缺失高级项回落 null，布尔项回落 false', () => {
    const values = fromRecord(makeRecord());
    expect(values.name).toBe('原知识库');
    expect(values.description).toBeNull();
    expect(values.rerankModelKey).toBeNull();
    expect(values.rankFeatureEnabled).toBe(false);
    expect(values.embeddingModelKey).toBe('embedding');
  });

  it('载荷归一化：去空白、空串转 null、布尔保留 false', () => {
    const data = {
      ...createDefaults(),
      autoQuestions: false,
      chunkOverlapChars: 20,
      chunkOverlapPercent: 10,
      chunkTargetChars: 1000,
      chunkingPreset: '',
      description: '  描述  ',
      embeddingModelKey: 'embedding',
      metadataSchemaJson: '  []  ',
      name: '  测试  ',
      parentChild: true,
      claimFilterEnabled: false,
      rerankModelKey: '',
      vectorOnly: false,
      vectorSimilarityWeight: 0.5,
      visualModelKey: '',
    } as AiKnowledgePayload;

    expect(buildPayload(data)).toEqual({
      autoQuestions: false,
      chunkOverlapChars: 20,
      chunkOverlapPercent: 10,
      chunkTargetChars: 1000,
      chunkingPreset: null,
      defaultOcrMode: null,
      description: '描述',
      embeddingModelKey: 'embedding',
      metadataSchemaJson: '[]',
      name: '测试',
      parentChild: true,
      claimFilterEnabled: false,
      rankFeatureEnabled: false,
      rerankModelKey: null,
      vectorOnly: false,
      vectorSimilarityWeight: 0.5,
      visualModelKey: null,
    });
  });

  it('变更分类：重建类与即时类分开且保持原有顺序', () => {
    const record = makeRecord({
      chunkTargetChars: 800,
      rankFeatureEnabled: false,
      vectorOnly: null,
    });
    const payload: AiKnowledgePayload = {
      ...createDefaults(),
      chunkTargetChars: 1000,
      embeddingModelKey: 'embedding-new',
      name: record.name,
      rankFeatureEnabled: true,
      vectorOnly: true,
    };

    const changes = collectChanges(record, payload, t);
    expect(changes.rebuild).toEqual([
      'pages.ai.knowledge.embeddingModel',
      'pages.ai.knowledge.chunkTargetLabel',
    ]);
    expect(changes.immediate).toEqual([
      'pages.ai.knowledge.vectorOnlyLabel',
      'pages.ai.knowledge.rankFeatureLabel',
    ]);
  });

  it('未变化字段不计入变更；null 与 undefined、空串视为等价', () => {
    const record = makeRecord({ chunkTargetChars: null });
    const payload = { ...fromRecord(record), name: record.name };
    expect(collectChanges(record, payload, t)).toEqual({
      immediate: [],
      rebuild: [],
    });
    expect(collectChanges(null, payload, t)).toEqual({
      immediate: [],
      rebuild: [],
    });

    expect(sameValue(null, undefined)).toBe(true);
    expect(sameValue('  a  ', 'a')).toBe(true);
    expect(sameValue(false, undefined)).toBe(true);
    expect(sameValue(0, '0')).toBe(true);
    expect(sameValue('a', 'b')).toBe(false);
  });

  it('自定义计数按区域统计，恢复后清零', () => {
    const data = {
      ...createDefaults(),
      autoQuestions: true,
      chunkTargetChars: 1000,
      metadataSchemaJson: '[]',
      rankFeatureEnabled: true,
      vectorSimilarityWeight: 0.5,
    } as AiKnowledgePayload;

    expect(countByArea(data, 'chunking')).toBe(3);
    expect(countByArea(data, 'retrieval')).toBe(2);

    restoreArea(data, 'chunking');
    expect(countByArea(data, 'chunking')).toBe(0);
    expect(data.rankFeatureEnabled).toBe(true);

    restoreArea(data, 'retrieval');
    expect(data.rankFeatureEnabled).toBe(false);
    expect(data.vectorSimilarityWeight).toBeNull();

    expect(readCountValue('   ', 'trimmed')).toBe('');
    expect(readCountValue(true, 'ifTrueOn')).toBe('on');
    expect(readCountValue(false, 'ifTrueOn')).toBeNull();
  });

  it('校验聚焦分组由字段表派生', () => {
    expect(fieldFocusGroup('metadataSchemaJson')).toBe('chunking');
    expect(fieldFocusGroup('rankFeatureEnabled')).toBe('retrieval');
    expect(fieldFocusGroup('name')).toBeUndefined();
  });
});
