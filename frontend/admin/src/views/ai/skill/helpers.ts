import type {
  AiSkillListQuery,
  AiSkillVersionSource,
} from '@/api/ai/skill/model';

/** 分页入参最小形状，与 useDualViewList 的 page 对象一致 */
export interface SkillPageParams {
  pageNum: number;
  pageSize: number;
}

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
 * 列表查询统一构造：表格代理与卡片视图共用，关键字固定映射为后端 `name`，
 * 空值不下发；时间区间原样透传 `params`（跨天半开区间由后端解释）。
 */
export function buildSkillListQuery(
  values: Record<string, any> | undefined,
  page: SkillPageParams,
): AiSkillListQuery {
  const keyword = String(values?.keyword ?? '').trim();
  const status = String(values?.status ?? '').trim();
  const rawParams = values?.params as
    undefined | { beginTime?: string; endTime?: string };
  const params: { beginTime?: string; endTime?: string } = {};
  if (rawParams?.beginTime) {
    params.beginTime = rawParams.beginTime;
  }
  if (rawParams?.endTime) {
    params.endTime = rawParams.endTime;
  }
  const query: AiSkillListQuery = {
    pageNum: page.pageNum,
    pageSize: page.pageSize,
  };
  if (keyword) {
    query.name = keyword;
  }
  if (status) {
    query.status = status as AiSkillListQuery['status'];
  }
  if (params.beginTime || params.endTime) {
    query.params = params;
  }
  return query;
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
