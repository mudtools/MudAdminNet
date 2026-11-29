/* eslint-disable @typescript-eslint/no-non-null-assertion -- 测试夹具已断言结构 */
import type { DefJson } from '@mud/contracts/workflow';

import { describe, expect, it } from 'vitest';

import { FlowParseError, parseDefinition } from '../parse.js';
import { serializeDocument } from '../serialize.js';

function serialDef(): DefJson {
  return {
    id: 12,
    flowCode: 'leave',
    flowName: '请假审批',
    modelValue: 'MIMIC',
    formBinding: null,
    nodeList: [
      {
        nodeType: 0,
        nodeCode: 'start',
        nodeName: '开始',
        nodeRatio: '0',
        skipList: [
          { nowNodeCode: 'start', nextNodeCode: 'apply', skipType: 'PASS' },
        ],
      },
      {
        nodeType: 1,
        nodeCode: 'apply',
        nodeName: '发起人',
        permissionFlag: '${initiator}',
        nodeRatio: '0',
        skipList: [
          { nowNodeCode: 'apply', nextNodeCode: 'gw1', skipType: 'PASS' },
        ],
      },
      {
        nodeType: 3,
        nodeCode: 'gw1',
        nodeName: '条件分支开始',
        nodeRatio: '0',
        skipList: [
          {
            nowNodeCode: 'gw1',
            nextNodeCode: 'big',
            skipType: 'PASS',
            skipName: '大额',
            skipCondition: 'gt@@amount|1000',
          },
          {
            nowNodeCode: 'gw1',
            nextNodeCode: 'small',
            skipType: 'PASS',
            skipName: '其他情况',
            skipCondition: '',
          },
        ],
      },
      {
        nodeType: 1,
        nodeCode: 'big',
        nodeName: '经理审批',
        permissionFlag: 'role:2@@dept:3',
        nodeRatio: '0',
        anyNodeSkip: 'apply',
        ext: '[{"code":"ButtonPermissionEnum","value":"back,copy"}]',
        skipList: [
          { nowNodeCode: 'big', nextNodeCode: 'gw2', skipType: 'PASS' },
        ],
      },
      {
        nodeType: 1,
        nodeCode: 'small',
        nodeName: '主管审批',
        permissionFlag: 'user:9',
        nodeRatio: '100',
        skipList: [
          { nowNodeCode: 'small', nextNodeCode: 'gw2', skipType: 'PASS' },
        ],
      },
      {
        nodeType: 3,
        nodeCode: 'gw2',
        nodeName: '条件分支结束',
        nodeRatio: '0',
        skipList: [
          { nowNodeCode: 'gw2', nextNodeCode: 'end', skipType: 'PASS' },
        ],
      },
      {
        nodeType: 2,
        nodeCode: 'end',
        nodeName: '结束',
        nodeRatio: '0',
        skipList: [],
      },
    ],
  };
}

describe('parseDefinition', () => {
  it('解析发起人、条件分支、驳回目标与扩展属性', () => {
    const doc = parseDefinition(serialDef());
    expect(doc.id).toBe('12');
    expect(doc.applicant.id).toBe('apply');
    expect(doc.applicant.permissionFlag).toEqual(['${initiator}']);
    expect(doc.startCode).toBe('start');
    expect(doc.endCode).toBe('end');
    expect(doc.steps).toHaveLength(1);

    const branch = doc.steps[0]!;
    expect(branch.kind).toBe('branch');
    if (branch.kind !== 'branch') return;
    expect(branch.gateway).toBe('serial');
    expect(branch.branches).toHaveLength(2);
    expect(branch.branches[0]!.condition).toBe('gt@@amount|1000');
    expect(branch.branches[1]!.condition).toBe('');

    const big = branch.branches[0]!.steps[0]!;
    expect(big.kind).toBe('approval');
    if (big.kind !== 'approval') return;
    expect(big.permissionFlag).toEqual(['role:2', 'dept:3']);
    expect(big.rejectTo).toBe('apply');
    expect(big.ext).toEqual({ ButtonPermissionEnum: ['back', 'copy'] });

    const small = branch.branches[1]!.steps[0]!;
    expect(small.kind).toBe('approval');
    if (small.kind !== 'approval') return;
    expect(small.collaborativeWay).toBe('countersign');
  });

  it('节点未配置绑定时保持 undefined，显式 NONE 归一为 null', () => {
    const def = serialDef();
    const document = parseDefinition(def);
    const branch = document.steps[0];
    if (branch?.kind !== 'branch') throw new Error('分支缺失');
    const step = branch.branches[0]?.steps[0];
    if (step?.kind !== 'approval') throw new Error('审批节点缺失');
    expect(step.formBinding).toBeUndefined();

    def.nodeList.find((node) => node.nodeCode === 'big')!.formBinding = {
      kind: 'NONE',
    };
    const explicitNone = parseDefinition(def);
    const noneBranch = explicitNone.steps[0];
    if (noneBranch?.kind !== 'branch') throw new Error('分支缺失');
    const noneStep = noneBranch.branches[0]?.steps[0];
    if (noneStep?.kind !== 'approval') throw new Error('审批节点缺失');
    expect(noneStep.formBinding).toBeNull();
  });

  it('节点绑定缺少精确版本时抛出带节点定位的 FlowParseError', () => {
    const def = serialDef();
    def.nodeList.find((node) => node.nodeCode === 'big')!.formBinding = {
      kind: 'ONLINE',
      formId: '88',
    } as unknown as NonNullable<DefJson['nodeList'][number]['formBinding']>;
    try {
      parseDefinition(def);
      throw new Error('应当解析失败');
    } catch (error) {
      expect(error).toBeInstanceOf(FlowParseError);
      expect((error as FlowParseError).issues[0]).toMatchObject({
        nodeCode: 'big',
      });
      expect((error as FlowParseError).message).toContain('formVersionId');
    }
  });

  it('业务描述符快照校验并保留在开始节点 ext', () => {
    const def = serialDef();
    def.formBinding = { kind: 'BUSINESS', route: '/workflow/leave' };
    const descriptor = {
      schemaVersion: 1 as const,
      engine: 'business-descriptor' as const,
      route: '/workflow/leave',
      fields: [
        {
          field: 'leaveDays',
          path: 'leaveDays',
          title: '请假天数',
          controlType: 'inputNumber',
          valueType: 'number' as const,
          valueShape: 'scalar' as const,
          allowedOperators: ['eq', 'gt'] as const,
          conditionable: true,
          permissionable: false,
          serverOwned: false,
        },
      ],
    };
    const start = def.nodeList.find((node) => node.nodeType === 0)!;
    start.ext = JSON.stringify([
      { code: 'BusinessFormDescriptor', value: descriptor },
    ]);
    const document = parseDefinition(def);
    expect(document.startExt?.BusinessFormDescriptor).toEqual(descriptor);
    const output = serializeDocument(document);
    expect(
      JSON.parse(output.nodeList.find((node) => node.nodeType === 0)!.ext!),
    ).toEqual([{ code: 'BusinessFormDescriptor', value: descriptor }]);

    descriptor.route = '/workflow/other';
    start.ext = JSON.stringify([
      { code: 'BusinessFormDescriptor', value: descriptor },
    ]);
    expect(() => parseDefinition(def)).toThrow(/route 与流程绑定不一致/);
  });

  it('业务描述符字段结构损坏时阻断', () => {
    const def = serialDef();
    def.formBinding = { kind: 'BUSINESS', route: '/workflow/leave' };
    def.nodeList.find((node) => node.nodeType === 0)!.ext = JSON.stringify([
      {
        code: 'BusinessFormDescriptor',
        value: {
          schemaVersion: 1,
          engine: 'business-descriptor',
          route: '/workflow/leave',
          fields: [{ field: 'leaveDays' }],
        },
      },
    ]);
    expect(() => parseDefinition(def)).toThrow(/字段路径/);
  });

  it('缺少开始节点时抛出带诊断的错误', () => {
    const def = serialDef();
    def.nodeList = def.nodeList.filter((node) => node.nodeType !== 0);
    expect(() => parseDefinition(def)).toThrow(FlowParseError);
  });

  it('审批节点多路 PASS 时阻断', () => {
    const def = serialDef();
    const apply = def.nodeList.find((node) => node.nodeCode === 'apply')!;
    apply.skipList.push({
      nowNodeCode: 'apply',
      nextNodeCode: 'small',
      skipType: 'PASS',
    });
    expect(() => parseDefinition(def)).toThrow(/多路审批通过/);
  });

  /**
   * 列表「新增」先建定义主表再跳设计器，历史空壳定义也可能没有节点：
   * 解析必须给出带定义元信息的空白草稿，否则设计器会退化为无 id 草稿，
   * 保存时另建一条新定义，用户配好的表单绑定随刷新丢失。
   */
  describe('无节点定义', () => {
    function emptyDef(overrides: Partial<DefJson> = {}): DefJson {
      return {
        id: 1002,
        flowCode: 'demo_online',
        flowName: '在线表单流程',
        modelValue: 'MIMIC',
        formBinding: { formId: '8801', formVersionId: 'v2', kind: 'ONLINE' },
        version: '1',
        isPublish: 0,
        nodeList: [],
        ...overrides,
      };
    }

    it('保留主键、基础信息与表单绑定，节点为空', () => {
      const document = parseDefinition(emptyDef());

      expect(document.id).toBe('1002');
      expect(document.flowCode).toBe('demo_online');
      expect(document.flowName).toBe('在线表单流程');
      expect(document.formBinding).toEqual({
        formId: '8801',
        formVersionId: 'v2',
        kind: 'ONLINE',
      });
      expect(document.version).toBe('1');
      expect(document.steps).toEqual([]);
      expect(document.startCode).toBe('start');
      expect(document.endCode).toBe('end');
      expect(document.applicant.id).toBe('apply');
    });

    it('首次保存补齐骨架且沿用原主键与表单绑定', () => {
      const output = serializeDocument(parseDefinition(emptyDef()));

      expect(output.id).toBe('1002');
      expect(output.formBinding).toEqual(emptyDef().formBinding);
      expect(output).not.toHaveProperty('formCustom');
      expect(output).not.toHaveProperty('formPath');
      expect(output.nodeList.map((node) => node.nodeCode)).toEqual([
        'start',
        'apply',
        'end',
      ]);

      const apply = output.nodeList.find((node) => node.nodeCode === 'apply')!;
      expect(apply.formBinding).toBeUndefined();
      expect(() => parseDefinition(output)).not.toThrow();
    });

    it('无 id 的空草稿不伪造主键', () => {
      const document = parseDefinition({
        modelValue: 'MIMIC',
        formBinding: null,
        nodeList: [],
      });

      expect(document.id).toBeNull();
      expect(document.flowCode).toBe('');
      expect(document.formBinding).toBeNull();
    });

    it('结构化绑定在无节点定义中归一并往返', () => {
      const binding = {
        formId: ' 8801 ',
        formVersionId: ' v2 ',
        kind: 'ONLINE' as const,
      };
      const document = parseDefinition(emptyDef({ formBinding: binding }));
      expect(document.formBinding).toEqual({
        formId: '8801',
        formVersionId: 'v2',
        kind: 'ONLINE',
      });
      expect(serializeDocument(document).formBinding).toEqual(
        document.formBinding,
      );
      expect(
        parseDefinition(emptyDef({ formBinding: { kind: 'NONE' } }))
          .formBinding,
      ).toBeNull();
    });

    it('非法结构化绑定直接阻断', () => {
      expect(() =>
        parseDefinition(
          emptyDef({
            formBinding: {
              kind: 'ONLINE',
              formId: '88',
            } as unknown as DefJson['formBinding'],
          }),
        ),
      ).toThrow(/formVersionId/);
    });

    it('表单绑定属性缺失时按无表单解析', () => {
      const { formBinding: _formBinding, ...withoutBinding } = emptyDef();

      const document = parseDefinition(withoutBinding as DefJson);

      expect(document.formBinding).toBeNull();
      expect(serializeDocument(document).formBinding).toBeNull();
    });

    it('定义级绑定缺失时阻断，不回退旧文本字段', () => {
      const def = emptyDef();
      const { formBinding: _formBinding, ...withoutBinding } = def;
      expect(() =>
        parseDefinition({
          ...withoutBinding,
          formCustom: 'Y',
          formPath: '8801',
        } as unknown as DefJson),
      ).toThrow(/定义级表单绑定/);
    });

    it('业务绑定仅保存 route 并可往返', () => {
      const document = parseDefinition(
        emptyDef({
          formBinding: { kind: 'BUSINESS', route: '/workflow/leave' },
        }),
      );
      expect(document.formBinding).toEqual({
        kind: 'BUSINESS',
        route: '/workflow/leave',
      });
      expect(serializeDocument(document).formBinding).toEqual(
        document.formBinding,
      );
    });

    it('revision、状态、可编辑性与 FormDesign 原样往返', () => {
      const formDesign = {
        formId: '8801',
        formVersionId: 'v2',
        version: 2,
        status: 0,
        schema: { rule: [] },
        formContentHash: 'sha256:abc',
        formCode: 'leave',
        formName: '请假',
        categoryId: '10',
      };
      const document = parseDefinition(
        emptyDef({
          designRevision: '1866123456789012345',
          definitionStatus: 'draft',
          canEdit: true,
          formDesign,
        }),
      );
      expect(document.designRevision).toBe('1866123456789012345');
      expect(document.definitionStatus).toBe('draft');
      expect(document.canEdit).toBe(true);
      expect(document.formDesign).toEqual(formDesign);
      const output = serializeDocument(document);
      expect(output.designRevision).toBe(document.designRevision);
      expect(output.definitionStatus).toBe(document.definitionStatus);
      expect(output.canEdit).toBe(document.canEdit);
      expect(output.formDesign).toEqual(formDesign);
    });
  });
});

describe('serializeDocument', () => {
  it('往返保持结构、办理人、条件与驳回目标', () => {
    const doc = parseDefinition(serialDef());
    const output = serializeDocument(doc);
    const again = parseDefinition(output);

    expect(again.applicant).toEqual(doc.applicant);
    expect(again.steps).toEqual(doc.steps);
    expect(again.startCode).toBe('start');
    expect(again.endCode).toBe('end');
  });

  it('permissionFlag 使用 @@ 拼接，ext 为 [{code,value}] 字符串', () => {
    const doc = parseDefinition(serialDef());
    const output = serializeDocument(doc);
    const big = output.nodeList.find((node) => node.nodeCode === 'big')!;
    expect(big.permissionFlag).toBe('role:2@@dept:3');
    expect(big.anyNodeSkip).toBe('apply');
    expect(JSON.parse(big.ext!)).toEqual([
      { code: 'ButtonPermissionEnum', value: 'back,copy' },
    ]);
    expect(big.coordinate).toMatch(/^\d+,\d+$/);
    for (const node of output.nodeList) {
      for (const skip of node.skipList) {
        expect(skip.skipType).toBe('PASS');
        expect(skip.coordinate).toMatch(/^\d+,\d+;\d+,\d+\|\d+,\d+$/);
      }
    }
  });

  it('不生成 REJECT 跳转', () => {
    const doc = parseDefinition(serialDef());
    const output = serializeDocument(doc);
    const types = output.nodeList.flatMap((node) =>
      node.skipList.map((skip) => skip.skipType),
    );
    expect(types.every((type) => type === 'PASS')).toBe(true);
  });

  it('损坏的 AutomationEnum 未编辑时原文透传，编辑后才替换', () => {
    const def = serialDef();
    const raw = '[{"type":"http","url":';
    def.nodeList.find((node) => node.nodeCode === 'big')!.ext = JSON.stringify([
      { code: 'NodeKindEnum', value: 'automation' },
      { code: 'AutomationEnum', value: raw },
    ]);
    const doc = parseDefinition(def);
    const step = doc.steps[0];
    if (step?.kind !== 'branch') throw new Error('分支缺失');
    const automation = step.branches[0]!.steps[0];
    if (automation?.kind !== 'approval') throw new Error('自动化节点缺失');
    expect(automation.automation).toBeUndefined();
    expect(automation.ext?.AutomationEnum).toBe(raw);

    const output = serializeDocument(doc);
    const ext = JSON.parse(
      output.nodeList.find((node) => node.nodeCode === 'big')!.ext!,
    ) as { code: string; value: string }[];
    expect(ext.find((item) => item.code === 'AutomationEnum')?.value).toBe(raw);

    automation.automation = [{ method: 'GET', type: 'http', url: '/health' }];
    const editedExt = JSON.parse(
      serializeDocument(doc).nodeList.find((node) => node.nodeCode === 'big')!
        .ext!,
    ) as { code: string; value: string }[];
    expect(
      JSON.parse(
        editedExt.find((item) => item.code === 'AutomationEnum')!.value,
      ),
    ).toEqual(automation.automation);
  });
});

/**
 * 安装种子 `demo_leave`（WorkflowInstallSeedContributor）的拓扑：
 * start → apply(发起人) → manager(审批) → end，另有 manager → apply 的 REJECT 边。
 * 经典画布移除后该定义按 MIMIC 打开，此用例锁住"装库后演示流程可用"。
 */
describe('演示种子定义（demo_leave）按 MIMIC 解析', () => {
  function demoLeaveDef(): DefJson {
    return {
      flowCode: 'demo_leave',
      flowName: '请假流程',
      modelValue: 'MIMIC',
      formBinding: { kind: 'BUSINESS', route: '/workflow/leave' },
      nodeList: [
        {
          nodeType: 0,
          nodeCode: 'start',
          nodeName: '开始',
          nodeRatio: '0',
          skipList: [
            { nowNodeCode: 'start', nextNodeCode: 'apply', skipType: 'PASS' },
          ],
        },
        {
          nodeType: 1,
          nodeCode: 'apply',
          nodeName: '请假申请',
          permissionFlag: '${initiator}',
          nodeRatio: '0',
          formBinding: { kind: 'BUSINESS', route: '/workflow/leave' },
          skipList: [
            { nowNodeCode: 'apply', nextNodeCode: 'manager', skipType: 'PASS' },
          ],
        },
        {
          nodeType: 1,
          nodeCode: 'manager',
          nodeName: '部门主管审批',
          permissionFlag: 'role:1',
          nodeRatio: '100',
          skipList: [
            { nowNodeCode: 'manager', nextNodeCode: 'end', skipType: 'PASS' },
            {
              nowNodeCode: 'manager',
              nextNodeCode: 'apply',
              skipType: 'REJECT',
            },
          ],
        },
        {
          nodeType: 2,
          nodeCode: 'end',
          nodeName: '结束',
          nodeRatio: '0',
          skipList: [],
        },
      ],
    };
  }

  it('解析出 1 个发起人 + 1 个审批步骤，驳回目标为申请人', () => {
    const document = parseDefinition(demoLeaveDef());

    expect(document.applicant.id).toBe('apply');
    expect(document.steps).toHaveLength(1);
    const step = document.steps[0]!;
    expect(step.kind).toBe('approval');
    expect(step.id).toBe('manager');
    if (step.kind === 'approval') {
      expect(step.rejectTo).toBe('apply');
    }
  });

  it('nodeRatio 带 @sequence 后缀时解析为顺签并被序列化回写', () => {
    const def = demoLeaveDef();
    def.nodeList.find((node) => node.nodeCode === 'manager')!.nodeRatio =
      '0@sequence';

    const document = parseDefinition(def);
    const step = document.steps[0]!;
    expect(step.kind).toBe('approval');
    if (step.kind === 'approval') {
      expect(step.collaborativeWay).toBe('sequence');
    }
    expect(
      serializeDocument(document).nodeList.find(
        (node) => node.nodeCode === 'manager',
      )!.nodeRatio,
    ).toBe('0@sequence');
  });
});
