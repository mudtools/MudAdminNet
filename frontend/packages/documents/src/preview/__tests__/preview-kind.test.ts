import { describe, expect, it } from 'vitest';

import {
  isDocumentPreviewTooLarge,
  normalizeDocumentSuffix,
  resolveDocumentPreviewKind,
} from '../preview-kind';

describe('文档预览类型判定', () => {
  it('按后缀识别 Office / PDF / 文本渲染器', () => {
    expect(resolveDocumentPreviewKind('a.docx')).toBe('docx');
    expect(resolveDocumentPreviewKind('a.xlsx')).toBe('excel');
    expect(resolveDocumentPreviewKind('a.xlsm')).toBe('excel');
    expect(resolveDocumentPreviewKind('a.xls')).toBe('legacy-excel');
    expect(resolveDocumentPreviewKind('a.pdf')).toBe('pdf');
    expect(resolveDocumentPreviewKind('a.pptx')).toBe('pptx');
    expect(resolveDocumentPreviewKind('a.md')).toBe('text');
    expect(resolveDocumentPreviewKind('a.json')).toBe('text');
    expect(resolveDocumentPreviewKind('a.png')).toBe('image');
    expect(resolveDocumentPreviewKind('a.JPG')).toBe('image');
    expect(resolveDocumentPreviewKind('a.jpeg')).toBe('image');
    expect(resolveDocumentPreviewKind('a.gif')).toBe('image');
    expect(resolveDocumentPreviewKind('a.webp')).toBe('image');
    expect(resolveDocumentPreviewKind('a.bmp')).toBe('image');
    expect(resolveDocumentPreviewKind('a.bin')).toBe('unsupported');
    expect(resolveDocumentPreviewKind('A.PDF')).toBe('pdf');
  });

  it('后缀优先于文件名，markdown 归一化为 md', () => {
    expect(resolveDocumentPreviewKind('a.txt', 'pdf')).toBe('pdf');
    expect(normalizeDocumentSuffix('a.markdown')).toBe('md');
    expect(normalizeDocumentSuffix('a.PDF')).toBe('pdf');
    expect(normalizeDocumentSuffix('a', ' .PDF ')).toBe('pdf');
  });

  it('无点号文件名、空白后缀与空值不误判扩展名', () => {
    expect(normalizeDocumentSuffix('README')).toBe('');
    expect(normalizeDocumentSuffix('pdf')).toBe('');
    expect(normalizeDocumentSuffix('a.pdf', '   ')).toBe('pdf');
    expect(normalizeDocumentSuffix(undefined, undefined)).toBe('');
    expect(resolveDocumentPreviewKind('pdf')).toBe('unsupported');
  });

  it('超过 50 MiB 判定为不可在线预览，非法体积不阻断', () => {
    expect(isDocumentPreviewTooLarge(50 * 1024 * 1024)).toBe(false);
    expect(isDocumentPreviewTooLarge(50 * 1024 * 1024 + 1)).toBe(true);
    expect(isDocumentPreviewTooLarge(String(50 * 1024 * 1024 + 1))).toBe(true);
    expect(isDocumentPreviewTooLarge(undefined)).toBe(false);
    expect(isDocumentPreviewTooLarge(null)).toBe(false);
    expect(isDocumentPreviewTooLarge('abc')).toBe(false);
    expect(isDocumentPreviewTooLarge('')).toBe(false);
    expect(isDocumentPreviewTooLarge(-1)).toBe(false);
  });
});
