import { describe, expect, it } from 'vitest';

import { buildDeptTree } from '../src/tree-data';

const source = [
  {
    id: 100,
    label: 'XXX科技',
    children: [
      {
        id: 101,
        label: '深圳总公司',
        children: [
          { id: 103, label: '研发部门' },
          { id: 104, label: '市场部门' },
        ],
      },
      {
        id: 201,
        label: '长沙分公司',
        children: [{ id: 203, label: '市场部门' }],
      },
    ],
  },
];

describe('dept-tree-select 数据归一化', () => {
  it('按父级链路拼出全路径，值保持后端原类型', () => {
    const tree = buildDeptTree(source);
    const [root] = tree;
    expect(root?.value).toBe(100);
    expect(root?.fullName).toBe('XXX科技');

    const sz = root?.children?.[0];
    expect(sz?.fullName).toBe('XXX科技 / 深圳总公司');
    expect(sz?.children?.[0]).toMatchObject({
      fullName: 'XXX科技 / 深圳总公司 / 研发部门',
      label: '研发部门',
      value: 103,
    });
  });

  it('叶子节点不带 children 字段，避免被渲染成可展开', () => {
    const tree = buildDeptTree(source);
    const leaf = tree[0]?.children?.[0]?.children?.[0];
    expect(leaf?.children).toBeUndefined();
  });

  it('字段名可映射（部门管理的 deptName / deptId）', () => {
    const tree = buildDeptTree(
      [
        {
          deptId: 1,
          deptName: '总部',
          children: [{ deptId: 2, deptName: '研发部' }],
        },
      ],
      { labelField: 'deptName', valueField: 'deptId' },
    );
    expect(tree[0]?.value).toBe(1);
    expect(tree[0]?.children?.[0]?.fullName).toBe('总部 / 研发部');
  });

  it('excludeId 连同子树一起剔除', () => {
    const tree = buildDeptTree(source, { excludeId: 101 });
    expect(tree[0]?.children).toHaveLength(1);
    expect(tree[0]?.children?.[0]?.label).toBe('长沙分公司');
  });

  it('分隔符为空串时全路径等于节点名', () => {
    const tree = buildDeptTree(source, { separator: '' });
    expect(tree[0]?.children?.[0]?.children?.[0]?.fullName).toBe(
      'XXX科技深圳总公司研发部门',
    );
  });

  it('空数据与非法节点不计入结果', () => {
    expect(buildDeptTree(undefined)).toEqual([]);
    expect(buildDeptTree([null, 1, 'x'] as unknown[])).toEqual([]);
  });

  it('pidField 支持把扁平列表建成树，且不污染入参', () => {
    const flat = [
      { deptId: 1, deptName: '总部', parentId: 0 },
      { deptId: 2, deptName: '深圳分公司', parentId: 1 },
      { deptId: 3, deptName: '研发部', parentId: 2 },
      { deptId: 4, deptName: '长沙分公司', parentId: 1 },
    ];

    const tree = buildDeptTree(flat, {
      labelField: 'deptName',
      pidField: 'parentId',
      valueField: 'deptId',
    });

    expect(tree).toHaveLength(1);
    expect(tree[0]?.children?.map((node) => node.label)).toEqual([
      '深圳分公司',
      '长沙分公司',
    ]);
    expect(tree[0]?.children?.[0]?.children?.[0]?.fullName).toBe(
      '总部 / 深圳分公司 / 研发部',
    );
    expect(flat[0]).not.toHaveProperty('children');
  });

  it('pidField 场景下 excludeId 仍然生效', () => {
    const tree = buildDeptTree(
      [
        { deptId: 1, deptName: '总部', parentId: 0 },
        { deptId: 2, deptName: '深圳分公司', parentId: 1 },
      ],
      {
        excludeId: 2,
        labelField: 'deptName',
        pidField: 'parentId',
        valueField: 'deptId',
      },
    );
    expect(tree[0]?.children).toBeUndefined();
  });
});
