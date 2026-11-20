/* eslint-disable @typescript-eslint/no-non-null-assertion -- 测试夹具已断言结构 */
import { describe, expect, it } from 'vitest';

import {
  isClassics,
  isGateWay,
  json2LogicFlowJson,
  logicFlowJsonToWarmFlow,
  setCommonStyle,
} from '../tool';

/**
 * 契约夹具：取自后端安装种子 `WorkflowInstallSeedContributor`（demo_leave 请假流程），
 * 坐标/ext 与库内真实数据同构，锁住 DefJson ↔ LogicFlow 双向转换的格式保真。
 */
function demoLeaveDef() {
  return {
    id: '900001',
    flowCode: 'demo_leave',
    flowName: '请假流程',
    modelValue: 'CLASSICS',
    category: '100',
    version: '1',
    formCustom: 'N',
    formPath: null,
    listenerType: null,
    listenerPath: null,
    nodeList: [
      {
        nodeType: 0,
        nodeCode: 'start',
        nodeName: '开始',
        nodeRatio: '0',
        coordinate: '150,200|150,200|0,0|0,0',
        skipList: [
          {
            id: '900020',
            nowNodeCode: 'start',
            nextNodeCode: 'apply',
            skipName: '开始→申请人',
            skipType: 'PASS',
            skipCondition: null,
            coordinate: '220,200|220,200|0,0|0,0',
          },
        ],
      },
      {
        nodeType: 1,
        nodeCode: 'apply',
        nodeName: '申请人',
        permissionFlag: '${initiator}',
        nodeRatio: '0',
        coordinate: '300,200|300,200|0,0|0,0',
        skipList: [
          {
            id: '900021',
            nowNodeCode: 'apply',
            nextNodeCode: 'manager',
            skipName: '提交审批',
            skipType: 'PASS',
            skipCondition: null,
            coordinate: '370,200|370,200|0,0|0,0',
          },
          {
            id: '900022',
            nowNodeCode: 'apply',
            nextNodeCode: 'apply',
            skipName: '退回申请人',
            skipType: 'REJECT',
            skipCondition: null,
            coordinate: '300,260|300,260|0,0|0,0',
          },
        ],
      },
      {
        nodeType: 1,
        nodeCode: 'manager',
        nodeName: '部门经理',
        permissionFlag: 'role:2',
        nodeRatio: '0',
        coordinate: '450,200|450,200|0,0|0,0',
        ext: '[{"code":"ButtonPermissionEnum","value":"back,copy,file"},{"code":"VariablesEnum","value":"leaveDays,leaveType"}]',
        skipList: [
          {
            id: '900023',
            nowNodeCode: 'manager',
            nextNodeCode: 'end',
            skipName: '审批通过',
            skipType: 'PASS',
            skipCondition: 'spel@@${leaveDays > 3}',
            coordinate: '520,200|520,200|0,0|0,0',
          },
          {
            id: '900024',
            nowNodeCode: 'manager',
            nextNodeCode: 'apply',
            skipName: '驳回申请人',
            skipType: 'REJECT',
            skipCondition: null,
            coordinate: '450,260|450,260|0,0|0,0',
          },
        ],
      },
      {
        nodeType: 2,
        nodeCode: 'end',
        nodeName: '结束',
        nodeRatio: '0',
        coordinate: '600,200|600,200|0,0|0,0',
        skipList: [],
      },
    ],
  };
}

describe('json2LogicFlowJson（DefJson → LogicFlow）', () => {
  it('节点类型映射与坐标解析保真', () => {
    const graph = json2LogicFlowJson(demoLeaveDef()) as any;
    expect(graph.nodes).toHaveLength(4);
    expect(graph.nodes.map((n: any) => n.type)).toEqual([
      'start',
      'between',
      'between',
      'end',
    ]);
    const apply = graph.nodes[1];
    expect(apply.id).toBe('apply');
    expect(apply.x).toBe(300);
    expect(apply.y).toBe(200);
    // 种子坐标为 4 段格式（x,y|textX,textY|0,0|0,0），上游仅识别 2 段，
    // 多余段被规范化丢弃，文字坐标回落到节点位置（引擎既有行为，不可更改）
    expect(apply.text).toEqual({ value: '申请人' });
    expect(apply.properties.permissionFlag).toBe('${initiator}');
  });

  it('ext JSON 字符串解析为对象，逗号值拆数组', () => {
    const graph = json2LogicFlowJson(demoLeaveDef()) as any;
    const manager = graph.nodes[2];
    expect(manager.properties.ext).toEqual({
      ButtonPermissionEnum: ['back', 'copy', 'file'],
      VariablesEnum: ['leaveDays', 'leaveType'],
    });
  });

  it('skipList 摊平为边，坐标多点与文字坐标解析保真', () => {
    const graph = json2LogicFlowJson(demoLeaveDef()) as any;
    expect(graph.edges).toHaveLength(5);
    const pass = graph.edges.find((e: any) => e.id === '900023');
    expect(pass.type).toBe('skip');
    expect(pass.sourceNodeId).toBe('manager');
    expect(pass.targetNodeId).toBe('end');
    expect(pass.properties.skipType).toBe('PASS');
    expect(pass.properties.skipCondition).toBe('spel@@${leaveDays > 3}');
    expect(pass.pointsList).toEqual([{ x: 520, y: 200 }]);
    expect(pass.startPoint).toEqual({ x: 520, y: 200 });
    expect(pass.endPoint).toEqual({ x: 520, y: 200 });
    // 边坐标解析取第 2 段为文字坐标（length>1 即取，与节点的 ===2 判定不同）
    expect(pass.text).toEqual({ x: 520, y: 200, value: '审批通过' });
  });
});

describe('logicFlowJsonToWarmFlow（LogicFlow → DefJson）', () => {
  it('双向往返：节点/跳转/坐标/ext 格式保真', () => {
    const def = demoLeaveDef();
    const graph = json2LogicFlowJson(structuredClone(def)) as any;
    const roundTrip = JSON.parse(logicFlowJsonToWarmFlow(graph));

    expect(roundTrip.flowCode).toBe('demo_leave');
    expect(roundTrip.modelValue).toBe('CLASSICS');
    expect(roundTrip.nodeList).toHaveLength(4);

    const manager = roundTrip.nodeList.find(
      (n: any) => n.nodeCode === 'manager',
    );
    // nodeType 反向映射为字符串数字键（上游契约）
    expect(manager.nodeType).toBe('1');
    expect(manager.permissionFlag).toBe('role:2');
    // 坐标规范化为 "x,y"（4 段种子的文字坐标段被丢弃，见上）
    expect(manager.coordinate).toBe('450,200');
    // ext 回组为 [{code,value}] JSON 字符串，数组值逗号拼接
    expect(JSON.parse(manager.ext)).toEqual([
      { code: 'ButtonPermissionEnum', value: 'back,copy,file' },
      { code: 'VariablesEnum', value: 'leaveDays,leaveType' },
    ]);
    // 跳转回组到源节点 skipList
    expect(manager.skipList).toHaveLength(2);
    const pass = manager.skipList.find((s: any) => s.skipType === 'PASS');
    expect(pass.nextNodeCode).toBe('end');
    expect(pass.skipCondition).toBe('spel@@${leaveDays > 3}');
    expect(pass.coordinate).toBe('520,200|520,200');
    // 上游先组装跳转、后把当前节点入列：now/nextNodeType 仅对已入列（更早的）节点有值，
    // 当前节点与后续节点均为 undefined，由后端保存时补全（引擎既有行为，不可更改）
    expect(pass.nowNodeType).toBeUndefined();
    expect(pass.nextNodeType).toBeUndefined();
  });

  it('2 段规范坐标：文字坐标双向往返保真', () => {
    const def = demoLeaveDef();
    def.nodeList[2]!.coordinate = '450,200|460,210';
    def.nodeList[2]!.skipList[0]!.coordinate = '520,200;540,220|530,205';
    const graph = json2LogicFlowJson(def) as any;
    const manager = graph.nodes[2];
    expect(manager.text).toEqual({ x: 460, y: 210, value: '部门经理' });
    const roundTrip = JSON.parse(logicFlowJsonToWarmFlow(graph));
    const rtManager = roundTrip.nodeList.find(
      (n: any) => n.nodeCode === 'manager',
    );
    expect(rtManager.coordinate).toBe('450,200|460,210');
    // 边多点坐标以 ; 分隔，文字坐标以 | 分隔
    expect(rtManager.skipList[0].coordinate).toBe('520,200;540,220|530,205');
  });

  it('ext 空值记录被过滤', () => {
    const def = demoLeaveDef();
    def.nodeList[2]!.ext =
      '[{"code":"ButtonPermissionEnum","value":"back"},{"code":"Empty","value":""}]';
    const graph = json2LogicFlowJson(def) as any;
    const roundTrip = JSON.parse(logicFlowJsonToWarmFlow(graph));
    const manager = roundTrip.nodeList.find(
      (n: any) => n.nodeCode === 'manager',
    );
    expect(JSON.parse(manager.ext)).toEqual([
      { code: 'ButtonPermissionEnum', value: 'back' },
    ]);
  });
});

describe('setCommonStyle（运行态状态色契约）', () => {
  it('默认三原色：已办实线/在办虚线/未办灰', () => {
    const done = setCommonStyle({}, { status: 2 }, 'node', 'classics') as any;
    expect(done.stroke).toBe('rgb(56,161,105)');
    expect(done.strokeDasharray).toBeUndefined();

    const todo = setCommonStyle({}, { status: 1 }, 'node', 'classics') as any;
    expect(todo.stroke).toBe('rgb(245,158,11)');
    expect(todo.strokeDasharray).toBe('5 4');

    const notDone = setCommonStyle({}, {}, 'node', 'classics') as any;
    expect(notDone.stroke).toBe('rgb(107,114,128)');
  });

  it('后端下发 chartStatusColor 优先于默认色', () => {
    const style = setCommonStyle(
      {},
      { status: 2, chartStatusColor: ['1,2,3', '4,5,6', '7,8,9'] },
      'node',
      'classics',
    ) as any;
    expect(style.stroke).toBe('rgb(1,2,3)');
    expect(style.fill).toBe('rgba(1,2,3, 0.08)');
  });
});

describe('模式/网关判定', () => {
  it('isClassics 仅认 CLASSICS', () => {
    expect(isClassics('CLASSICS')).toBe(true);
    expect(isClassics('MIMIC')).toBe(false);
  });

  it('isGateWay 覆盖三类网关', () => {
    expect(isGateWay('serial')).toBe(true);
    expect(isGateWay('parallel')).toBe(true);
    expect(isGateWay('inclusive')).toBe(true);
    expect(isGateWay('between')).toBe(false);
  });
});
