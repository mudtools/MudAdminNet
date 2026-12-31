/**
 * 从 Markdown 正文提取表格（`| 列 | 列 |` + 分隔行），供「保存为文档」导出 Excel 使用。
 * 与后端 `DocumentGenerateSheetBo` 同名同形（sheetName/headers/rows）。
 */
export interface MarkdownTable {
  sheetName: string;
  headers: string[];
  rows: string[][];
}

/** 表格分隔行：允许对齐冒号与连字符，至少包含一个连字符。 */
const SEPARATOR_PATTERN = /^\|?[\s:|-]*-[\s:|-]*\|[\s:|-]*$/;

/** 提取全部表格；没有表格时返回空数组（调用方据此禁用 xlsx，避免生成只有表头的空表）。 */
export function extractMarkdownTables(markdown: string): MarkdownTable[] {
  const lines = (markdown ?? '')
    .replaceAll('\r\n', '\n')
    .replaceAll('\r', '\n')
    .split('\n');
  const tables: MarkdownTable[] = [];
  let index = 0;
  while (index < lines.length) {
    const line = lines[index]?.trim() ?? '';
    const next = lines[index + 1]?.trim() ?? '';
    if (
      !line.startsWith('|') ||
      !next.startsWith('|') ||
      !SEPARATOR_PATTERN.test(next)
    ) {
      index += 1;
      continue;
    }
    const headers = splitRow(line);
    const rows: string[][] = [];
    let cursor = index + 2;
    while (cursor < lines.length) {
      const row = lines[cursor]?.trim() ?? '';
      if (!row.startsWith('|')) {
        break;
      }
      const cells = splitRow(row);
      if (cells.length === headers.length) {
        rows.push(cells);
      }
      cursor += 1;
    }
    if (headers.length > 0) {
      tables.push({
        sheetName: `Sheet${tables.length + 1}`,
        headers,
        rows,
      });
    }
    index = cursor;
  }
  return tables;
}

/** 按未转义的竖线切分单元格，`\|` 还原为字面竖线。 */
function splitRow(line: string): string[] {
  const text = line.trim().replace(/^\|/, '').replace(/\|$/, '');
  const cells: string[] = [];
  let current = '';
  for (let index = 0; index < text.length; index += 1) {
    const char = text[index];
    if (char === '\\' && text[index + 1] === '|') {
      current += '|';
      index += 1;
      continue;
    }
    if (char === '|') {
      cells.push(current.trim());
      current = '';
      continue;
    }
    current += char ?? '';
  }
  cells.push(current.trim());
  return cells;
}
