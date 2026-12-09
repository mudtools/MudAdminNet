import { beforeEach, describe, expect, it } from 'vitest';

import {
  buildMetadataFilter,
  createEmptyFilterDraft,
  metadataFilterOperators,
  parseMetadataSchema,
} from '../metadata-filter';

const schemaJson = JSON.stringify({
  fields: [
    { key: '密级', type: 'string', enum: ['公开', '内部', '秘密'] },
    { key: '年份', type: 'number' },
    { key: '部门', type: 'string', important: true },
  ],
});

describe('元数据过滤构造器', () => {
  let fields: ReturnType<typeof parseMetadataSchema>;

  beforeEach(() => {
    fields = parseMetadataSchema(schemaJson);
  });

  it('解析对象包裹与裸数组两种 schema 形态', () => {
    const wrapped = parseMetadataSchema(
      JSON.stringify({ fields: [{ key: 'a' }] }),
    );
    const bare = parseMetadataSchema(
      JSON.stringify([{ key: 'b', enum: ['x'] }]),
    );

    expect(wrapped).toEqual([
      { key: 'a', type: null, description: null, enum: null, important: false },
    ]);
    expect(bare[0]).toMatchObject({ key: 'b', enum: ['x'] });
  });

  it('schema 非法或空白时按未声明处理', () => {
    expect(parseMetadataSchema(null)).toEqual([]);
    expect(parseMetadataSchema('')).toEqual([]);
    expect(parseMetadataSchema('{坏 JSON')).toEqual([]);
    expect(parseMetadataSchema('{"fields":"x"}')).toEqual([]);
  });

  it('空草稿不产生过滤条件', () => {
    const result = buildMetadataFilter(createEmptyFilterDraft(), fields);

    expect(result.filter).toBeNull();
    expect(result.errors).toEqual([]);
  });

  it('合法条件原样组装为提交载荷', () => {
    const result = buildMetadataFilter(
      {
        logic: 'or',
        conditions: [
          { key: '部门', op: 'contains', value: '研发' },
          { key: '密级', op: 'in', value: '公开,内部' },
        ],
      },
      fields,
    );

    expect(result.errors).toEqual([]);
    expect(result.filter).toEqual({
      logic: 'or',
      conditions: [
        { key: '部门', op: 'contains', value: '研发' },
        { key: '密级', op: 'in', value: '公开,内部' },
      ],
    });
  });

  it('为空/不为空操作符不需要比较值', () => {
    const result = buildMetadataFilter(
      {
        logic: 'and',
        conditions: [{ key: '部门', op: 'empty', value: '' }],
      },
      fields,
    );

    expect(result.errors).toEqual([]);
    expect(result.filter?.conditions[0]).toEqual({
      key: '部门',
      op: 'empty',
      value: null,
    });
  });

  it('缺少字段、非法操作符与缺失比较值分别给出结构化错误', () => {
    const result = buildMetadataFilter(
      {
        logic: 'and',
        conditions: [
          { key: '', op: 'contains', value: 'x' },
          { key: '密级', op: '~=', value: 'x' },
          { key: '年份', op: '>', value: '' },
        ],
      },
      fields,
    );

    expect(result.filter).toBeNull();
    expect(result.errors).toEqual([
      { code: 'missingField', index: 0 },
      { code: 'unsupportedOp', index: 1, op: '~=' },
      { code: 'valueRequired', index: 2, op: '>' },
    ]);
  });

  it('schema 已声明时拒绝不属于库级 schema 的字段', () => {
    const result = buildMetadataFilter(
      {
        logic: 'and',
        conditions: [{ key: '不存在的字段', op: 'contains', value: 'x' }],
      },
      fields,
    );

    expect(result.filter).toBeNull();
    expect(result.errors).toEqual([
      { code: 'unknownField', index: 0, key: '不存在的字段' },
    ]);
  });

  it('枚举字段校验取值白名单，in 按逗号拆分逐项校验', () => {
    const invalid = buildMetadataFilter(
      {
        logic: 'and',
        conditions: [{ key: '密级', op: 'in', value: '公开,绝密' }],
      },
      fields,
    );
    expect(invalid.errors).toEqual([
      {
        allowed: '公开,内部,秘密',
        code: 'enumMismatch',
        index: 0,
        key: '密级',
        received: '绝密',
      },
    ]);

    const valid = buildMetadataFilter(
      {
        logic: 'and',
        conditions: [{ key: '密级', op: '=', value: '内部' }],
      },
      fields,
    );
    expect(valid.errors).toEqual([]);
  });

  it('全部条件被过滤后为空时按不过滤处理', () => {
    const result = buildMetadataFilter(
      { logic: 'and', conditions: [{ key: '', op: '', value: '  ' }] },
      fields,
    );

    expect(result.filter).toBeNull();
    expect(result.errors).toEqual([]);
  });

  it('操作符目录与后端归一化集合一致（14 个）', () => {
    expect(metadataFilterOperators).toHaveLength(14);
    expect(metadataFilterOperators.map((item) => item.value)).toEqual([
      'contains',
      'not contains',
      'in',
      'not in',
      'start with',
      'end with',
      'empty',
      'not empty',
      '=',
      '≠',
      '>',
      '<',
      '≥',
      '≤',
    ]);
  });
});
