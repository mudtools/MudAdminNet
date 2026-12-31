import { describe, expect, it } from 'vitest';

import { extractMarkdownTables } from '../core/tables.js';

describe('extractMarkdownTables', () => {
  it('把 Markdown 表格解析为工作表', () => {
    const markdown = [
      '结论如下：',
      '',
      '| 姓名 | 部门 |',
      '| --- | --- |',
      '| 张三 | 研发 |',
      '| 李四 | 销售 |',
      '',
      '以上。',
    ].join('\n');

    const tables = extractMarkdownTables(markdown);

    expect(tables).toHaveLength(1);
    expect(tables[0]?.headers).toEqual(['姓名', '部门']);
    expect(tables[0]?.rows).toEqual([
      ['张三', '研发'],
      ['李四', '销售'],
    ]);
  });

  it('支持多个表格与对齐标记', () => {
    const markdown = [
      '| A | B |',
      '| :--- | ---: |',
      '| 1 | 2 |',
      '',
      '| C |',
      '| --- |',
      '| 3 |',
    ].join('\n');

    const tables = extractMarkdownTables(markdown);

    expect(tables).toHaveLength(2);
    expect(tables[1]?.headers).toEqual(['C']);
    expect(tables[1]?.rows).toEqual([['3']]);
    expect(tables.map((item) => item.sheetName)).toEqual(['Sheet1', 'Sheet2']);
  });

  it('没有表格时返回空数组，并忽略列数不一致的行', () => {
    expect(extractMarkdownTables('没有表格')).toEqual([]);

    const tables = extractMarkdownTables(
      ['| A | B |', '| --- | --- |', '| 只有一列 |', '| 1 | 2 |'].join('\n'),
    );
    expect(tables[0]?.rows).toEqual([['1', '2']]);
  });

  it('支持 CRLF、转义竖线与空输入', () => {
    expect(extractMarkdownTables('')).toEqual([]);

    const markdown = [
      '| 名称 | 表达式 |',
      '| --- | --- |',
      '| 或运算 | a \\| b |',
      '',
    ].join('\r\n');
    const tables = extractMarkdownTables(markdown);
    expect(tables).toHaveLength(1);
    expect(tables[0]?.headers).toEqual(['名称', '表达式']);
    expect(tables[0]?.rows).toEqual([['或运算', 'a | b']]);
  });

  it('分隔行必须包含连字符，缺分隔行不算表格', () => {
    expect(
      extractMarkdownTables(['| A | B |', '| : | : |', '| 1 | 2 |'].join('\n')),
    ).toEqual([]);
    expect(
      extractMarkdownTables(['| A | B |', '| --- | --- |'].join('\n'))[0]?.rows,
    ).toEqual([]);
  });
});
