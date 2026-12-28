import type {
  AiKnowledgeChunkPipeline,
  AiKnowledgeChunkPipelineKind,
  AiKnowledgeChunkPipelinePayload,
} from '@/api/ai/knowledge/model';

/** 人工切块边界契约版本；与服务端 AiKnowledgeManualChunkBoundaries.SupportedVersion 对齐 */
export const MANUAL_BOUNDARIES_VERSION = 1;

/** 人工边界数量上限；与服务端 AiKnowledgeManualChunkBoundaries.MaxBoundaries 对齐 */
export const MANUAL_BOUNDARIES_MAX_COUNT = 4000;

export interface ManualBoundaryInput {
  end: number;
  start: number;
}

export type ManualBoundaryIssue =
  | 'endNotGreater'
  | 'invalidNumber'
  | 'negativeStart'
  | 'overlap'
  | 'tooMany';

/** 常用 DSL 快速填充：只生成静态合法结构，最终仍由服务端严格解析 */
export const PIPELINE_DSL_PRESETS: Record<string, string> = {
  paragraphMerge: JSON.stringify(
    {
      operators: [
        { mode: 'paragraph', op: 'split' },
        { mode: 'by_size', op: 'merge', target_chars: 600 },
        { mode: 'drop_empty', op: 'filter' },
      ],
      version: 1,
    },
    null,
    2,
  ),
  qaParse: JSON.stringify(
    {
      operators: [{ op: 'qa_parse' }],
      version: 1,
    },
    null,
    2,
  ),
  semanticMerge: JSON.stringify(
    {
      operators: [
        { mode: 'sentence', op: 'split' },
        { mode: 'by_size', op: 'merge', target_chars: 500 },
      ],
      version: 1,
    },
    null,
    2,
  ),
  tableRows: JSON.stringify(
    {
      operators: [{ op: 'table_rows_per_chunk', rows: 20 }],
      version: 1,
    },
    null,
    2,
  ),
  titleHierarchy: JSON.stringify(
    {
      operators: [
        { cap: 0, levels: 3, op: 'title_hierarchy', root_as_heading: false },
      ],
      version: 1,
    },
    null,
    2,
  ),
};

/**
 * 规整新建管线载荷：template 与 dsl 字段互斥，避免「快照与 DSL 同时生效」。
 * 空值统一收敛为 null，由服务端按可空语义处理。
 */
export function normalizePipelinePayload(
  payload: AiKnowledgeChunkPipelinePayload,
): AiKnowledgeChunkPipelinePayload {
  const kind = (payload.kind ?? 'template').trim().toLowerCase();
  const normalizedKind: AiKnowledgeChunkPipelineKind =
    kind === 'dsl' ? 'dsl' : 'template';
  const name = payload.name.trim();

  if (normalizedKind === 'dsl') {
    return {
      dslJson: payload.dslJson?.trim() || null,
      kind: 'dsl',
      name,
    };
  }

  return {
    chunkOverlapChars: payload.chunkOverlapChars ?? null,
    chunkOverlapPercent: payload.chunkOverlapPercent ?? null,
    chunkTargetChars: payload.chunkTargetChars ?? null,
    chunkingPreset: payload.chunkingPreset?.trim() || null,
    kind: 'template',
    name,
    parentChild: payload.parentChild ?? null,
    tableRowsPerChunk: payload.tableRowsPerChunk ?? null,
  };
}

/** 校验人工边界输入（提交前给出可读原因）；返回问题代码，null 表示通过 */
export function findManualBoundaryIssue(
  items: readonly ManualBoundaryInput[],
): ManualBoundaryIssue | null {
  if (items.length > MANUAL_BOUNDARIES_MAX_COUNT) {
    return 'tooMany';
  }

  const sorted = [...items].sort((a, b) => a.start - b.start);
  let cursor = -1;
  for (const item of sorted) {
    if (
      !Number.isInteger(item.start) ||
      !Number.isInteger(item.end) ||
      Number.isNaN(item.start) ||
      Number.isNaN(item.end)
    ) {
      return 'invalidNumber';
    }
    if (item.start < 0) {
      return 'negativeStart';
    }
    if (item.end <= item.start) {
      return 'endNotGreater';
    }
    if (item.start < cursor) {
      return 'overlap';
    }
    cursor = item.end;
  }
  return null;
}

/** 序列化人工边界 JSON；结构非法时返回 null */
export function toManualBoundariesJson(
  items: readonly ManualBoundaryInput[],
): string | null {
  if (findManualBoundaryIssue(items) !== null) {
    return null;
  }
  const sorted = [...items].sort((a, b) => a.start - b.start);
  return JSON.stringify({
    boundaries: sorted.map((item) => ({ end: item.end, start: item.start })),
    version: MANUAL_BOUNDARIES_VERSION,
  });
}

/**
 * 解析已保存的人工边界 JSON，供编辑回显；仅接受契约结构，未知字段/类型一律返回 null。
 * 坐标越界/重叠留给索引期复验，这里只做结构读取。
 */
export function parseManualBoundariesJson(
  json: null | string,
): ManualBoundaryInput[] | null {
  if (!json || !json.trim()) {
    return [];
  }

  let value: unknown;
  try {
    value = JSON.parse(json);
  } catch {
    return null;
  }

  if (!value || typeof value !== 'object' || Array.isArray(value)) {
    return null;
  }
  const record = value as Record<string, unknown>;
  const keys = Object.keys(record);
  if (
    record.version !== MANUAL_BOUNDARIES_VERSION ||
    !Array.isArray(record.boundaries) ||
    keys.some((key) => key !== 'version' && key !== 'boundaries')
  ) {
    return null;
  }

  const result: ManualBoundaryInput[] = [];
  for (const item of record.boundaries) {
    if (!item || typeof item !== 'object' || Array.isArray(item)) {
      return null;
    }
    const row = item as Record<string, unknown>;
    if (
      !Number.isInteger(row.start) ||
      !Number.isInteger(row.end) ||
      Object.keys(row).some((key) => key !== 'start' && key !== 'end')
    ) {
      return null;
    }
    result.push({ end: row.end as number, start: row.start as number });
  }
  return result;
}

/** 管线配置摘要：template 读快照字段，dsl 读算子序列；解析失败回落种类文案 */
export function describePipeline(pipeline: AiKnowledgeChunkPipeline): string {
  if (pipeline.kind === 'dsl') {
    try {
      const value = JSON.parse(pipeline.dslJson ?? '{}') as {
        operators?: Array<Record<string, unknown>>;
      };
      const operators = value.operators ?? [];
      return operators
        .map((item) => {
          const mode = typeof item.mode === 'string' ? `(${item.mode})` : '';
          return `${String(item.op)}${mode}`;
        })
        .join(' → ');
    } catch {
      return 'DSL';
    }
  }

  try {
    const value = JSON.parse(pipeline.templateSnapshotJson ?? '{}') as Record<
      string,
      unknown
    >;
    const parts: string[] = [];
    if (typeof value.preset === 'string') {
      parts.push(`preset=${value.preset}`);
    }
    if (typeof value.target_chars === 'number') {
      parts.push(`target=${value.target_chars}`);
    }
    if (typeof value.overlap_chars === 'number') {
      parts.push(`overlap=${value.overlap_chars}`);
    }
    if (typeof value.overlap_percent === 'number') {
      parts.push(`overlap_percent=${value.overlap_percent}`);
    }
    if (typeof value.parent_child === 'boolean') {
      parts.push(`parent_child=${value.parent_child ? 'on' : 'off'}`);
    }
    if (typeof value.table_rows_per_chunk === 'number') {
      parts.push(`rows=${value.table_rows_per_chunk}`);
    }
    return parts.length > 0 ? parts.join(' · ') : 'template';
  } catch {
    return 'template';
  }
}

/** 展示用短哈希：完整值仍通过 Tooltip 透出，避免列表过宽 */
export function shortPipelineHash(hash: null | string): string {
  return hash ? hash.slice(0, 12) : '-';
}
