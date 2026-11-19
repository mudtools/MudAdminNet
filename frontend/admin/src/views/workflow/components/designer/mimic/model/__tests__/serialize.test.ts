import type { FlowDocument } from '../types';

/* eslint-disable @typescript-eslint/no-non-null-assertion -- 测试夹具已断言结构 */
import { describe, expect, it } from 'vitest';

import { parseDefinition } from '../parse';
import { serializeDocument } from '../serialize';
import { createEmptyDocument } from '../types';

function documentWithNestedBranch(): FlowDocument {
  const doc = createEmptyDocument();
  doc.flowName = '嵌套流程';
  doc.flowCode = 'nested';
  doc.steps = [
    {
      kind: 'approval',
      id: 'a',
      name: '初审',
      permissionFlag: ['role:1'],
      collaborativeWay: 'or',
      formCustom: 'N',
    },
    {
      kind: 'branch',
      id: 'outer',
      gateway: 'serial',
      startCode: 'outer',
      endCode: 'gw_outer_end',
      branches: [
        {
          id: 'outer__branch_0',
          name: '大额',
          condition: 'gt@@amount|1000',
          steps: [
            {
              kind: 'approval',
              id: 'c',
              name: '经理',
              permissionFlag: ['role:2'],
              collaborativeWay: 'vote',
              vote: { type: 'ratio', value: '60' },
              formCustom: 'N',
            },
          ],
        },
        {
          id: 'outer__branch_1',
          name: '其他情况',
          condition: '',
          steps: [
            {
              kind: 'branch',
              id: 'inner',
              gateway: 'parallel',
              startCode: 'inner',
              endCode: 'gw_inner_end',
              branches: [
                {
                  id: 'inner__branch_0',
                  name: '并行A',
                  condition: '',
                  steps: [
                    {
                      kind: 'approval',
                      id: 'e',
                      name: '财务',
                      permissionFlag: ['dept:9'],
                      collaborativeWay: 'or',
                      formCustom: 'N',
                    },
                  ],
                },
                {
                  id: 'inner__branch_1',
                  name: '并行B',
                  condition: '',
                  steps: [
                    {
                      kind: 'approval',
                      id: 'f',
                      name: '法务',
                      permissionFlag: ['post:3'],
                      collaborativeWay: 'countersign',
                      formCustom: 'N',
                    },
                  ],
                },
              ],
            },
          ],
        },
      ],
    },
    {
      kind: 'approval',
      id: 'g',
      name: '归档',
      permissionFlag: ['role:8'],
      collaborativeWay: 'or',
      formCustom: 'N',
    },
  ];
  return doc;
}

describe('serializeDocument 嵌套与票签', () => {
  it('嵌套分支可序列化并重新解析', () => {
    const doc = documentWithNestedBranch();
    const output = serializeDocument(doc);
    const again = parseDefinition(output);
    expect(again.steps).toEqual(doc.steps);
  });

  it('票签表达式原样写入 nodeRatio', () => {
    const doc = createEmptyDocument();
    doc.flowCode = 'vote';
    doc.flowName = '票签';
    doc.steps = [
      {
        kind: 'approval',
        id: 'v',
        name: '票签节点',
        permissionFlag: ['role:1', 'role:2', 'role:3'],
        collaborativeWay: 'vote',
        vote: { type: 'expression', value: 'spel@@#{#pass > 1}' },
      },
    ];
    const output = serializeDocument(doc);
    const node = output.nodeList.find((item) => item.nodeCode === 'v')!;
    expect(node.nodeRatio).toBe('spel@@#{#pass > 1}');
    const again = parseDefinition(output);
    const step = again.steps[0]!;
    expect(step.kind).toBe('approval');
    if (step.kind !== 'approval') return;
    expect(step.vote).toEqual({
      type: 'expression',
      value: 'spel@@#{#pass > 1}',
    });
  });
});
