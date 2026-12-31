import type { TreeImportErrorVo } from '@mud/contracts';
import type { MudTranslate } from '@mud/ui/locales';

/** CSV 单元格转义：含分隔符/引号/换行时用双引号包裹并翻倍内部引号 */
export function escapeCsvCell(value: string) {
  return /[",\n\r]/.test(value) ? `"${value.replaceAll('"', '""')}"` : value;
}

export function rawLineOf(text: string, rowNumber: number) {
  return text.replace(/\r\n/g, '\n').replace(/\r/g, '\n').split('\n')[
    rowNumber - 1
  ];
}

export function buildTreeImportErrorCsv(options: {
  activeTab: 'excel' | 'text';
  errors: TreeImportErrorVo[];
  t: MudTranslate;
  text: string;
}) {
  const { activeTab, errors, t, text } = options;
  const withRaw = activeTab === 'text';
  const header = [
    t('pages.common.treeImport.errorRow'),
    t('pages.common.treeImport.errorCode'),
    t('pages.common.treeImport.errorReason'),
  ];
  if (withRaw) {
    header.push(t('pages.common.treeImport.rawRow'));
  }
  const lines = errors.map((error) => {
    const cells = [String(error.rowNumber), error.code, error.message];
    if (withRaw) {
      cells.push(rawLineOf(text, error.rowNumber) ?? '');
    }
    return cells.map(escapeCsvCell).join(',');
  });
  // 表头同样可能含分隔符/引号（如英文文案），逐格转义
  return `\uFEFF${[header.map(escapeCsvCell).join(','), ...lines].join('\n')}`;
}
