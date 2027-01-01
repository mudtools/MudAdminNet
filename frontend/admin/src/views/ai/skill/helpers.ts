import type {
  AiSkill,
  AiSkillMetadata,
  AiSkillVersionSource,
} from '@/api/ai/skill/model';

import { parseDate } from '@mud/foundation';

/** 字节数 → 人类可读（列表/详情/版本行共用，避免各处各写一套口径） */
export function formatBytes(bytes?: null | number): string {
  if (bytes === undefined || bytes === null || bytes < 0) {
    return '-';
  }
  if (bytes < 1024) {
    return `${bytes} B`;
  }
  const units = ['KB', 'MB', 'GB'];
  let value = bytes / 1024;
  let unitIndex = 0;
  while (value >= 1024 && unitIndex < units.length - 1) {
    value /= 1024;
    unitIndex += 1;
  }
  return `${value.toFixed(value >= 100 ? 0 : 1)} ${units[unitIndex]}`;
}

/** SHA-256 摘要展示：截前 8 位，空值返回 '-'（不暴露完整指纹到列表页） */
export function shortSha256(sha256?: null | string): string {
  return sha256 ? `${sha256.slice(0, 8)}…` : '-';
}

/** 展示时间回退：updateTime 为空时回退 createTime，两者皆空才显示 '-' */
export function displayTime(
  updateTime?: null | string,
  createTime?: null | string,
): string {
  return updateTime || createTime || '-';
}

/**
 * 技能全量清单的本地筛选：关键字匹配名称（不区分大小写）、状态精确匹配、
 * 创建时间按半开区间 `[beginTime, endTime)` 过滤，空条件不生效。
 */
export function filterSkills(
  rows: AiSkill[],
  values: Record<string, any> | undefined,
): AiSkill[] {
  const keyword = String(values?.keyword ?? '')
    .trim()
    .toLowerCase();
  const status = String(values?.status ?? '').trim();
  const rawParams = values?.params as
    undefined | { beginTime?: string; endTime?: string };
  const begin = parseDate(rawParams?.beginTime)?.valueOf();
  const end = parseDate(rawParams?.endTime)?.valueOf();
  return rows.filter((row) => {
    if (keyword && !row.name.toLowerCase().includes(keyword)) {
      return false;
    }
    if (status && status !== '-1' && row.status !== status) {
      return false;
    }
    const created = parseDate(row.createTime)?.valueOf();
    if (begin !== undefined && (created === undefined || created < begin)) {
      return false;
    }
    if (end !== undefined && (created === undefined || created >= end)) {
      return false;
    }
    return true;
  });
}

/** 元数据上限：与后端领域常量 AiSkillMetadata 保持一致 */
export const SKILL_METADATA_LIMITS = {
  boundTools: 20,
  intents: 10,
  itemChars: 100,
  mcpServerIds: 10,
  requiredPermissions: 10,
  tags: 10,
  toolKeyChars: 200,
  variableLength: 50,
  variables: 20,
  versionChars: 50,
} as const;

export type SkillMetadataField =
  | 'boundTools'
  | 'intents'
  | 'mcpServerIds'
  | 'requiredPermissions'
  | 'tags'
  | 'variables';

const FIELD_LIMITS: Record<
  SkillMetadataField,
  { chars: number; count: number }
> = {
  boundTools: {
    chars: SKILL_METADATA_LIMITS.toolKeyChars,
    count: SKILL_METADATA_LIMITS.boundTools,
  },
  intents: {
    chars: SKILL_METADATA_LIMITS.itemChars,
    count: SKILL_METADATA_LIMITS.intents,
  },
  mcpServerIds: {
    chars: SKILL_METADATA_LIMITS.itemChars,
    count: SKILL_METADATA_LIMITS.mcpServerIds,
  },
  requiredPermissions: {
    chars: SKILL_METADATA_LIMITS.itemChars,
    count: SKILL_METADATA_LIMITS.requiredPermissions,
  },
  tags: {
    chars: SKILL_METADATA_LIMITS.itemChars,
    count: SKILL_METADATA_LIMITS.tags,
  },
  variables: {
    chars: SKILL_METADATA_LIMITS.variableLength,
    count: SKILL_METADATA_LIMITS.variables,
  },
};

const VARIABLE_NAME_PATTERN = /^[a-z][a-z0-9_]*$/;

/** 元数据表单：列表字段统一用逗号分隔文本编辑，提交前再拆分清洗 */
export interface SkillMetadataForm {
  boundTools: string;
  intents: string;
  mcpServerIds: string;
  priority: null | number;
  requiredPermissions: string;
  tags: string;
  variables: string;
  version: string;
}

/** 拆分逗号分隔的清单输入（中英文逗号），去空白并丢弃空项 */
export function splitMetadataList(raw: string): string[] {
  const values = raw
    .split(/[,，]/)
    .map((item) => item.trim())
    .filter(Boolean);
  return [...new Set(values)];
}

function joinMetadataList(values?: null | string[]): string {
  return values?.join(', ') ?? '';
}

/** 版本详情元数据 → 表单（旧包无元数据时全部留空） */
export function toMetadataForm(
  metadata?: AiSkillMetadata | null,
): SkillMetadataForm {
  return {
    boundTools: joinMetadataList(metadata?.boundTools),
    intents: joinMetadataList(metadata?.intents),
    mcpServerIds: joinMetadataList(metadata?.mcpServerIds),
    priority: metadata?.priority ?? 0,
    requiredPermissions: joinMetadataList(metadata?.requiredPermissions),
    tags: joinMetadataList(metadata?.tags),
    variables: joinMetadataList(metadata?.variables),
    version: metadata?.version ?? '',
  };
}

/** 表单 → 提交用元数据（空值清洗后不下发空字符串） */
export function fromMetadataForm(form: SkillMetadataForm): AiSkillMetadata {
  return {
    boundTools: splitMetadataList(form.boundTools),
    intents: splitMetadataList(form.intents),
    mcpServerIds: splitMetadataList(form.mcpServerIds),
    priority: form.priority ?? 0,
    requiredPermissions: splitMetadataList(form.requiredPermissions),
    tags: splitMetadataList(form.tags),
    variables: splitMetadataList(form.variables),
    version: form.version.trim() || null,
  };
}

/** 是否未声明任何元数据字段（用于详情页空态判断） */
export function isEmptyMetadata(metadata?: AiSkillMetadata | null): boolean {
  if (!metadata) {
    return true;
  }
  return (
    !metadata.version &&
    metadata.priority === 0 &&
    metadata.tags.length === 0 &&
    metadata.intents.length === 0 &&
    metadata.boundTools.length === 0 &&
    metadata.requiredPermissions.length === 0 &&
    metadata.mcpServerIds.length === 0 &&
    metadata.variables.length === 0
  );
}

export interface MetadataValidationIssue {
  field?: SkillMetadataField;
  key: 'itemTooLong' | 'listTooMany' | 'variableInvalid' | 'versionTooLong';
  max?: number;
  name?: string;
}

/** 元数据表单结构校验（不含工具键 / 权限码存在性，存在性由后端裁决） */
export function validateMetadataForm(
  form: SkillMetadataForm,
): MetadataValidationIssue[] {
  const issues: MetadataValidationIssue[] = [];
  const version = form.version.trim();
  if (version.length > SKILL_METADATA_LIMITS.versionChars) {
    issues.push({
      key: 'versionTooLong',
      max: SKILL_METADATA_LIMITS.versionChars,
    });
  }

  (Object.keys(FIELD_LIMITS) as SkillMetadataField[]).forEach((field) => {
    const limit = FIELD_LIMITS[field];
    const values = splitMetadataList(form[field]);
    if (values.length > limit.count) {
      issues.push({ field, key: 'listTooMany', max: limit.count });
      return;
    }
    values.forEach((value) => {
      if (value.length > limit.chars) {
        issues.push({ field, key: 'itemTooLong', max: limit.chars });
      }
    });
  });

  splitMetadataList(form.variables).forEach((variable) => {
    if (!VARIABLE_NAME_PATTERN.test(variable)) {
      issues.push({ key: 'variableInvalid', name: variable });
    }
  });

  return issues;
}

export interface DiffLine {
  /** 行内容（add 行取新文本，remove 行取旧文本） */
  text: string;
  type: 'add' | 'remove' | 'same';
}

const normalizeLines = (content: string) =>
  content.replaceAll('\r\n', '\n').replaceAll('\r', '\n').split('\n');

/** 行级 LCS 差异：新增行 / 删除行 / 未变化行，供版本对比着色 */
export function diffLines(previous: string, next: string): DiffLine[] {
  const oldLines = normalizeLines(previous);
  const newLines = normalizeLines(next);
  const oldCount = oldLines.length;
  const newCount = newLines.length;
  const table = Array.from(
    { length: oldCount + 1 },
    () => new Uint32Array(newCount + 1),
  );
  const at = (row: number, column: number) => table[row]?.[column] ?? 0;
  for (let i = oldCount - 1; i >= 0; i -= 1) {
    const row = table[i];
    if (!row) {
      continue;
    }
    for (let j = newCount - 1; j >= 0; j -= 1) {
      row[j] =
        oldLines[i] === newLines[j]
          ? at(i + 1, j + 1) + 1
          : Math.max(at(i + 1, j), at(i, j + 1));
    }
  }
  const result: DiffLine[] = [];
  let i = 0;
  let j = 0;
  while (i < oldCount && j < newCount) {
    if (oldLines[i] === newLines[j]) {
      result.push({ text: newLines[j] ?? '', type: 'same' });
      i += 1;
      j += 1;
    } else if (at(i + 1, j) >= at(i, j + 1)) {
      result.push({ text: oldLines[i] ?? '', type: 'remove' });
      i += 1;
    } else {
      result.push({ text: newLines[j] ?? '', type: 'add' });
      j += 1;
    }
  }
  while (i < oldCount) {
    result.push({ text: oldLines[i] ?? '', type: 'remove' });
    i += 1;
  }
  while (j < newCount) {
    result.push({ text: newLines[j] ?? '', type: 'add' });
    j += 1;
  }
  return result;
}

export const versionSourceKey: Record<AiSkillVersionSource, string> = {
  Edit: 'pages.ai.skill.sourceEdit',
  Rollback: 'pages.ai.skill.sourceRollback',
  Upload: 'pages.ai.skill.sourceUpload',
};

export const versionSourceColor: Record<AiSkillVersionSource, string> = {
  Edit: 'blue',
  Rollback: 'orange',
  Upload: 'green',
};

/** 智能体版本状态（Draft / Published / Archived）展示映射 */
export function agentVersionStatusKey(status: string): string {
  if (status === 'Draft') {
    return 'pages.ai.skill.agentStatusDraft';
  }
  if (status === 'Published') {
    return 'pages.ai.skill.agentStatusPublished';
  }
  if (status === 'Archived') {
    return 'pages.ai.skill.agentStatusArchived';
  }
  return status;
}

export function agentVersionStatusColor(status: string): string {
  if (status === 'Published') {
    return 'green';
  }
  if (status === 'Draft') {
    return 'blue';
  }
  return 'default';
}
