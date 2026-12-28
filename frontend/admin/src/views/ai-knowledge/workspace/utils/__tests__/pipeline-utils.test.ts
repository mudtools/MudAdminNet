import type {
  AiKnowledgeChunkPipeline,
  AiKnowledgeChunkPipelinePayload,
} from '@/api/ai/knowledge/model';

import { describe, expect, it } from 'vitest';

import {
  describePipeline,
  findManualBoundaryIssue,
  MANUAL_BOUNDARIES_MAX_COUNT,
  normalizePipelinePayload,
  parseManualBoundariesJson,
  PIPELINE_DSL_PRESETS,
  shortPipelineHash,
  toManualBoundariesJson,
} from '../pipeline-utils';

function payload(
  overrides: Partial<AiKnowledgeChunkPipelinePayload> = {},
): AiKnowledgeChunkPipelinePayload {
  return {
    kind: 'template',
    name: '默认模板',
    ...overrides,
  };
}

describe('切块管线载荷', () => {
  it('模板丢弃 DSL 字段并收敛空值', () => {
    const normalized = normalizePipelinePayload(
      payload({
        chunkOverlapChars: undefined,
        chunkTargetChars: 600,
        dslJson: '{"version":1}',
        name: '  默认模板  ',
      }),
    );

    expect(normalized).toEqual({
      chunkOverlapChars: null,
      chunkOverlapPercent: null,
      chunkTargetChars: 600,
      chunkingPreset: null,
      kind: 'template',
      name: '默认模板',
      parentChild: null,
      tableRowsPerChunk: null,
    });
    expect(normalized.dslJson).toBeUndefined();
  });

  it('DSL 只保留名称与 DSL，忽略模板字段', () => {
    const normalized = normalizePipelinePayload(
      payload({
        chunkTargetChars: 800,
        dslJson: '  {"version":1,"operators":[]}  ',
        kind: 'dsl',
      }),
    );

    expect(normalized.kind).toBe('dsl');
    expect(normalized.dslJson).toBe('{"version":1,"operators":[]}');
    expect(normalized.chunkTargetChars).toBeUndefined();
  });

  it('未知种类按模板处理', () => {
    expect(normalizePipelinePayload(payload({ kind: 'manual' })).kind).toBe(
      'template',
    );
  });

  it('快速填充均为合法 JSON', () => {
    expect(Object.keys(PIPELINE_DSL_PRESETS)).toContain('paragraphMerge');
    for (const json of Object.values(PIPELINE_DSL_PRESETS)) {
      expect(() => JSON.parse(json)).not.toThrow();
    }
  });
});

describe('人工边界契约', () => {
  it('拒绝非整数、负起点、终点不大于起点与重叠边界', () => {
    expect(findManualBoundaryIssue([{ end: 3, start: 1 }])).toBeNull();
    expect(findManualBoundaryIssue([{ end: 2.5, start: 1 }])).toBe(
      'invalidNumber',
    );
    expect(findManualBoundaryIssue([{ end: 2, start: -1 }])).toBe(
      'negativeStart',
    );
    expect(findManualBoundaryIssue([{ end: 1, start: 1 }])).toBe(
      'endNotGreater',
    );
    expect(
      findManualBoundaryIssue([
        { end: 10, start: 0 },
        { end: 20, start: 5 },
      ]),
    ).toBe('overlap');
    expect(
      findManualBoundaryIssue(
        Array.from({ length: MANUAL_BOUNDARIES_MAX_COUNT + 1 }, (_, index) => ({
          end: index * 2 + 2,
          start: index * 2,
        })),
      ),
    ).toBe('tooMany');
  });

  it('序列化时排序并输出严格契约结构', () => {
    expect(
      toManualBoundariesJson([
        { end: 200, start: 100 },
        { end: 99, start: 0 },
      ]),
    ).toBe(
      JSON.stringify({
        boundaries: [
          { end: 99, start: 0 },
          { end: 200, start: 100 },
        ],
        version: 1,
      }),
    );
  });

  it('非法输入返回 null，解析回显拒绝未知字段', () => {
    expect(toManualBoundariesJson([{ end: 1, start: 1 }])).toBeNull();
    expect(parseManualBoundariesJson(null)).toEqual([]);
    expect(parseManualBoundariesJson('')).toEqual([]);
    expect(
      parseManualBoundariesJson(
        JSON.stringify({ boundaries: [], version: 1, extra: true }),
      ),
    ).toBeNull();
    expect(
      parseManualBoundariesJson(
        JSON.stringify({ boundaries: [{ end: 5, start: 1 }], version: 1 }),
      ),
    ).toEqual([{ end: 5, start: 1 }]);
    expect(parseManualBoundariesJson('{')).toBeNull();
  });
});

describe('管线展示辅助', () => {
  function pipeline(overrides: Partial<AiKnowledgeChunkPipeline> = {}) {
    return {
      id: 'pv-1',
      knowledgeId: '77',
      kind: 'template',
      name: '层级切分',
      pipelineHash: 'abcdef0123456789',
      pipelineVersion: 3,
      ...overrides,
    } as AiKnowledgeChunkPipeline;
  }

  it('摘要 DSL 算子与模板快照', () => {
    expect(
      describePipeline(
        pipeline({
          dslJson:
            '{"version":1,"operators":[{"op":"split","mode":"sentence"},{"op":"merge"}]}',
          kind: 'dsl',
        }),
      ),
    ).toBe('split(sentence) → merge');
    expect(
      describePipeline(
        pipeline({
          templateSnapshotJson: JSON.stringify({
            overlap_chars: 60,
            preset: 'paper',
            target_chars: 600,
          }),
        }),
      ),
    ).toBe('preset=paper · target=600 · overlap=60');
  });

  it('短哈希回落占位符', () => {
    expect(shortPipelineHash('abcdef0123456789')).toBe('abcdef012345');
    expect(shortPipelineHash(null)).toBe('-');
  });
});
