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

/**
 * 展示时间回退：updateTime 为空时回退 createTime，两者皆空才显示 '-'。
 * 修复 PRD-25 P0-4「卡片/列表出现 "-" 时间」：后端聚合视图 UpdateTime 可能为 null。
 */
export function displayTime(
  updateTime?: null | string,
  createTime?: null | string,
): string {
  return updateTime || createTime || '-';
}
