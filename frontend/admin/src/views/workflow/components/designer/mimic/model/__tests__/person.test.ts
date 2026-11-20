import { describe, expect, it } from 'vitest';

import { DEPT_LEADER_FLAG, INITIATOR_FLAG, PERSON_RULES } from '../person';
import { permissionFlagLabel } from '../summary';

describe('person rules', () => {
  it('发起人/部门负责人标识与后端解析口径一致', () => {
    expect(INITIATOR_FLAG).toBe('${initiator}');
    expect(DEPT_LEADER_FLAG).toBe(
      '#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}',
    );
  });

  it('快捷规则覆盖五类业务语义', () => {
    const kinds = PERSON_RULES.map((rule) => rule.kind);
    expect(kinds).toEqual(
      expect.arrayContaining([
        'user',
        'initiator',
        'role',
        'dept',
        'post',
        'dept-leader',
      ]),
    );
  });

  it('办理人标签能识别部门负责人', () => {
    expect(permissionFlagLabel(DEPT_LEADER_FLAG)).toBe('发起人部门负责人');
    expect(permissionFlagLabel(INITIATOR_FLAG)).toBe('发起人');
  });
});
