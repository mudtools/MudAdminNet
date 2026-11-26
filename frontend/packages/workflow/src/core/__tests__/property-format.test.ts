import type { NodeEventFields } from '../property-format.js';

import { describe, expect, it } from 'vitest';

import {
  buildNodeRatio,
  buildSkipCondition,
  collaborativeWayFromRatio,
  formatNodeEventLabel,
  initExtDefaults,
  joinListenerPath,
  joinListenerType,
  joinPermissionFlag,
  parseListenerRows,
  parseNodeRatio,
  parsePermissionFlag,
  parseSkipCondition,
  validateExpression,
  validatePassCount,
  validatePassRatio,
} from '../property-format.js';

describe('skipCondition 解析/组装（契约 §4.2）', () => {
  it('表达式类：spel/default/snel 前缀 @@ 分隔', () => {
    expect(parseSkipCondition('spel@@#{@bean.check()}')).toEqual({
      condition: '',
      conditionType: 'spel',
      conditionValue: '#{@bean.check()}',
    });
    expect(parseSkipCondition('default@@${initiator}')).toEqual({
      condition: '',
      conditionType: 'default',
      conditionValue: '${initiator}',
    });
    expect(parseSkipCondition('snel@@#{x > 1}')).toEqual({
      condition: '',
      conditionType: 'snel',
      conditionValue: '#{x > 1}',
    });
  });

  it('比较类：type@@条件名|值', () => {
    expect(parseSkipCondition('gt@@day|3')).toEqual({
      condition: 'day',
      conditionType: 'gt',
      conditionValue: '3',
    });
    expect(parseSkipCondition('like@@name|张')).toEqual({
      condition: 'name',
      conditionType: 'like',
      conditionValue: '张',
    });
  });

  it('空值与缺省段', () => {
    expect(parseSkipCondition('')).toEqual({
      condition: '',
      conditionType: '',
      conditionValue: '',
    });
    expect(parseSkipCondition('gt@@|3')).toEqual({
      condition: '',
      conditionType: 'gt',
      conditionValue: '3',
    });
  });

  it('组装往返保真', () => {
    for (const raw of [
      'spel@@#{@bean.check()}',
      'default@@${initiator}',
      'gt@@day|3',
      'eq@@name|abc',
      'gt@@|3',
    ]) {
      expect(buildSkipCondition(parseSkipCondition(raw))).toBe(raw);
    }
  });

  it('无类型时组装为空串；比较类缺条件名保留 | 分隔', () => {
    expect(buildSkipCondition({ conditionType: '' })).toBe('');
    expect(
      buildSkipCondition({ conditionType: 'gt', conditionValue: '3' }),
    ).toBe('gt@@|3');
  });
});

describe('nodeRatio 解析/组装（契约 §4.2）', () => {
  it('纯数字归 passRatio', () => {
    expect(parseNodeRatio('50')).toEqual({
      nodeRatioType: 'passRatio',
      nodeRatioValue: '50',
    });
    expect(parseNodeRatio()).toEqual({
      nodeRatioType: 'passRatio',
      nodeRatioValue: '',
    });
  });

  it('人数类 = 分隔、表达式类 @@ 分隔', () => {
    expect(parseNodeRatio('passCount=2')).toEqual({
      nodeRatioType: 'passCount',
      nodeRatioValue: '2',
    });
    expect(parseNodeRatio('rejectCount=1')).toEqual({
      nodeRatioType: 'rejectCount',
      nodeRatioValue: '1',
    });
    expect(parseNodeRatio('spel@@#{@bean.ratio()}')).toEqual({
      nodeRatioType: 'spel',
      nodeRatioValue: '#{@bean.ratio()}',
    });
  });

  it('组装往返保真', () => {
    for (const raw of [
      '50',
      'passCount=2',
      'rejectCount=1',
      'spel@@#{x}',
      'default@@${x}',
    ]) {
      const { nodeRatioType, nodeRatioValue } = parseNodeRatio(raw);
      expect(buildNodeRatio(nodeRatioType, nodeRatioValue)).toBe(raw);
    }
  });

  it('协作方式推断：0/100 或签、其他会签', () => {
    expect(collaborativeWayFromRatio('0')).toBe('1');
    expect(collaborativeWayFromRatio('100')).toBe('3');
    expect(collaborativeWayFromRatio('50')).toBe('2');
    expect(collaborativeWayFromRatio('passCount=2')).toBe('2');
    expect(collaborativeWayFromRatio('spel@@#{x}')).toBe('2');
    expect(collaborativeWayFromRatio('0@sequence')).toBe('4');
    expect(collaborativeWayFromRatio('100@sequence')).toBe('4');
    expect(collaborativeWayFromRatio()).toBe('1');
    expect(collaborativeWayFromRatio('')).toBe('1');
  });
});

describe('监听器/权限标识拼接（契约 §4.2）', () => {
  it('监听器 type 逗号、path @@ 按序配对', () => {
    const rows = parseListenerRows('start,finish', 'com.a.Start@@com.a.Finish');
    expect(rows).toEqual([
      { listenerType: 'start', listenerPath: 'com.a.Start' },
      { listenerType: 'finish', listenerPath: 'com.a.Finish' },
    ]);
    expect(joinListenerType(rows)).toBe('start,finish');
    expect(joinListenerPath(rows)).toBe('com.a.Start@@com.a.Finish');
  });

  it('监听器空 type 返回空数组；path 缺省段为 undefined', () => {
    expect(parseListenerRows('', 'x')).toEqual([]);
    expect(parseListenerRows('start')).toEqual([
      { listenerType: 'start', listenerPath: undefined },
    ]);
    expect(joinListenerPath([{ listenerType: 'start' }])).toBe('');
  });

  it('权限标识 @@ 拆分/过滤空项拼接', () => {
    expect(parsePermissionFlag('1@@role:2')).toEqual(['1', 'role:2']);
    expect(parsePermissionFlag('')).toEqual(['']);
    expect(parsePermissionFlag()).toEqual(['']);
    expect(parsePermissionFlag(['1'])).toEqual(['1']);
    expect(joinPermissionFlag(['1', '', 'role:2'])).toBe('1@@role:2');
  });
});

describe('扩展属性默认值（node-ext dict 回填）', () => {
  const dict = [
    { label: '甲', value: 'a', selected: true },
    { label: '乙', value: 'b', selected: false },
    { label: '丙', value: 'c', selected: true },
  ];

  it('多选未赋值回填 selected 字符串数组', () => {
    const ext = initExtDefaults({}, [
      { code: 'x', type: 3, multiple: true, dict },
    ]);
    expect(ext.x).toEqual(['a', 'c']);
  });

  it('单选未赋值回填首个 selected；无 selected 为 null', () => {
    const ext = initExtDefaults({}, [
      { code: 'x', type: 4, multiple: false, dict },
    ]);
    expect(ext.x).toBe('a');
    const none = initExtDefaults({}, [
      {
        code: 'y',
        type: 4,
        multiple: false,
        dict: [{ label: '甲', value: 'a', selected: false }],
      },
    ]);
    expect(none.y).toBeNull();
  });

  it('多选已有逗号字符串转数组；数组保持；空值转空数组', () => {
    const childs = [{ code: 'x', type: 3, multiple: true, dict }];
    expect(initExtDefaults({ x: 'a,b' }, childs).x).toEqual(['a', 'b']);
    expect(initExtDefaults({ x: ['a'] }, childs).x).toEqual(['a']);
    expect(initExtDefaults({ x: '' }, childs).x).toEqual([]);
  });

  it('非下拉/选择控件不动；不修改入参对象', () => {
    const source = { x: 'keep' };
    const ext = initExtDefaults(source, [
      { code: 'x', type: 1, dict },
      { code: 'y', type: 6 },
    ]);
    expect(ext.x).toBe('keep');
    expect(source).toEqual({ x: 'keep' });
  });
});

describe('会签/表达式校验（与后端保存期拒绝规则一致）', () => {
  it('passRatio：0.001~100、最多三位小数', () => {
    expect(validatePassRatio('50')).toBeNull();
    expect(validatePassRatio('0.001')).toBeNull();
    expect(validatePassRatio('100')).toBeNull();
    expect(validatePassRatio('33.333')).toBeNull();
    expect(validatePassRatio('')).not.toBeNull();
    expect(validatePassRatio('0')).not.toBeNull();
    expect(validatePassRatio('101')).not.toBeNull();
    expect(validatePassRatio('abc')).not.toBeNull();
    expect(validatePassRatio('33.3333')).not.toBeNull();
  });

  it('passCount/rejectCount：正整数，容忍前缀', () => {
    expect(validatePassCount('2')).toBeNull();
    expect(validatePassCount('passCount=2')).toBeNull();
    expect(validatePassCount('rejectCount=1')).toBeNull();
    expect(validatePassCount('0')).not.toBeNull();
    expect(validatePassCount('-1')).not.toBeNull();
    expect(validatePassCount('1.5')).not.toBeNull();
    expect(validatePassCount('')).not.toBeNull();
  });

  it('表达式：default ${...}、spel/snel #{...}', () => {
    expect(validateExpression('default', '${initiator}')).toBeNull();
    expect(validateExpression('default', 'default@@${initiator}')).toBeNull();
    expect(validateExpression('default', 'abc')).not.toBeNull();
    expect(validateExpression('spel', '#{@bean.check()}')).toBeNull();
    expect(validateExpression('spel', '${x}')).not.toBeNull();
    expect(validateExpression('snel', '#{x > 1}')).toBeNull();
    expect(validateExpression('spel', '')).not.toBeNull();
  });
});

describe('节点事件只读提示（两套设计器共用文案）', () => {
  it('字段名必须是 DefJson 原样（eventType/eventName/attachedToNodeCode）', () => {
    expect(
      formatNodeEventLabel({
        eventType: 'TIMER_BOUNDARY',
        eventName: 'timeout',
        attachedToNodeCode: 'manager',
        interrupting: 'Y',
      }),
    ).toBe('TIMER_BOUNDARY，事件名 timeout，挂载于 manager，中断');
  });

  it('短键名不产生文案（防再次读错字段）', () => {
    const legacy = { type: 'TIMER_START' } as unknown as NodeEventFields;
    expect(formatNodeEventLabel(legacy)).toBe('');
  });

  it('无事件与缺省段落', () => {
    expect(formatNodeEventLabel(undefined)).toBe('');
    expect(formatNodeEventLabel({})).toBe('');
    expect(formatNodeEventLabel({ eventType: 'MESSAGE_CATCH' })).toBe(
      'MESSAGE_CATCH，非中断',
    );
  });
});
