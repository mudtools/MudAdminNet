import { describe, expect, it } from 'vitest';

import {
  DEPT_LEADER_FLAG,
  formFieldRuleFlag,
  INITIATOR_FLAG,
  isNodeRuleFlag,
  PERSON_RULES,
} from '../person.js';
import { permissionFlagLabel } from '../summary.js';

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
        'form-user',
        'form-dept',
      ]),
    );
  });

  it('表单字段办理人生成 formData 路径标识', () => {
    expect(formFieldRuleFlag('user', 'approver')).toBe(
      'formUser:formData.approver',
    );
    expect(formFieldRuleFlag('dept', 'formData.deptIds')).toBe(
      'formDept:formData.deptIds',
    );
    expect(isNodeRuleFlag('formUser:formData.approver')).toBe(true);
    expect(isNodeRuleFlag('formDept:formData.deptIds')).toBe(true);
    expect(permissionFlagLabel('formUser:formData.approver')).toBe(
      '表单人员(formData.approver)',
    );
    expect(permissionFlagLabel('formDept:formData.deptIds')).toBe(
      '表单部门(formData.deptIds)',
    );
  });

  it('办理人标签能识别部门负责人', () => {
    expect(permissionFlagLabel(DEPT_LEADER_FLAG)).toBe('发起人部门负责人');
    expect(permissionFlagLabel(INITIATOR_FLAG)).toBe('发起人');
  });

  it('识别只能由节点面板写入、人员弹窗不可选的规则标识', () => {
    expect(isNodeRuleFlag('manager')).toBe(true);
    expect(isNodeRuleFlag('deptLeader')).toBe(true);
    expect(isNodeRuleFlag('level:dept:1..3')).toBe(true);
    expect(isNodeRuleFlag('level:manager:1..*')).toBe(true);
    expect(isNodeRuleFlag(INITIATOR_FLAG)).toBe(true);
    expect(isNodeRuleFlag('$initiator')).toBe(true);
    expect(isNodeRuleFlag(DEPT_LEADER_FLAG)).toBe(true);
  });

  it('人员弹窗可选标识不误判为节点规则', () => {
    expect(isNodeRuleFlag(undefined)).toBe(false);
    expect(isNodeRuleFlag('')).toBe(false);
    expect(isNodeRuleFlag('1024')).toBe(false);
    expect(isNodeRuleFlag('role:1')).toBe(false);
    expect(isNodeRuleFlag('dept:2')).toBe(false);
    expect(isNodeRuleFlag('post:3')).toBe(false);
    expect(isNodeRuleFlag('${handler}')).toBe(false);
  });
});
