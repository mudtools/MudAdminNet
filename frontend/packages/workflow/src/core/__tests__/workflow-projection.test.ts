import type { FlowHisTaskInfo } from '@mud/contracts/workflow';

import type { FlowTaskInfo, WorkflowExecutionForm } from '../runtime-types.js';

import { describe, expect, it } from 'vitest';

import {
  normalizeBusinessTitle,
  normalizeFieldPermissions,
  parseAttachmentIds,
  parseWorkflowFormData,
  projectWorkflowDetail,
  projectWorkflowForm,
  projectWorkflowTaskCard,
  workflowFieldTitleMap,
} from '../workflow-projection.js';

const item: FlowTaskInfo = {
  applyNode: false,
  businessId: 'leave:8',
  businessTitle: '年假申请',
  buttonList: ['back', 'transfer'],
  ccUnread: true,
  claimable: false,
  createByName: '张三',
  definitionId: 'definition-1',
  flowName: '请假流程',
  flowStatus: 'waiting',
  formCustom: 'Y',
  id: 'task-1',
  instanceId: 'instance-1',
  nodeName: '部门审批',
  nodeType: 1,
};

const executionForm: WorkflowExecutionForm = {
  data: JSON.stringify({ days: 3, reason: '旅游', secret: '隐藏值' }),
  fieldPermissions: {
    days: 'readonly',
    reason: 'required',
    secret: 'hidden',
  },
  form: {
    formContent: '{"designer":"internal"}',
    formName: '请假表单',
    formType: 1,
    hasDraft: true,
    id: 'form-1',
    isPublish: 1,
    version: '1',
  },
};

describe('工作流只读投影', () => {
  it('列表卡片不依赖应用字典和日期库', () => {
    const card = projectWorkflowTaskCard(item);
    expect(card.title).toBe('年假申请');
    expect(card.flowName).toBe('请假流程');
    expect(card.applicant).toBe('张三');
    // 翻译缺失时回退“未知状态”，不在前端复刻业务状态中文映射（真值在 wf_business_status）
    expect(card.status).toBe('未知状态');
    expect(
      projectWorkflowTaskCard({ ...item, flowStatusName: '待审核' }).status,
    ).toBe('待审核');
    expect(card.unread).toBe(true);
  });

  it('历史业务标题中的 ISO 时间部分收敛为日历日期', () => {
    const card = projectWorkflowTaskCard({
      ...item,
      businessTitle: '请假申请 2026-12-01T00:00:00.000~2026-12-09T00:00:00.000',
    });
    expect(card.title).toBe('请假申请 2026-12-01~2026-12-09');
    expect(normalizeBusinessTitle('普通标题')).toBe('普通标题');
    expect(normalizeBusinessTitle(null)).toBe('');
  });

  it('解析在线表单数据、字段权限并剔除隐藏字段', () => {
    const projection = projectWorkflowDetail({
      executionForm,
      hasEditAccess: true,
      item,
      panel: 'waiting',
      taskDetail: item,
    });
    expect(projection.form.data).toEqual({
      days: 3,
      reason: '旅游',
      secret: '隐藏值',
    });
    expect(projection.form.fields).toEqual([
      { key: 'days', label: 'days', mode: 'readonly', value: 3 },
      { key: 'reason', label: 'reason', mode: 'required', value: '旅游' },
    ]);
    expect(projection.form.kind).toBe('online');
  });

  it('只下发运行态数据，不把设计器配置带入只读投影', () => {
    const projection = projectWorkflowDetail({
      executionForm,
      item,
      panel: 'finished',
    });
    expect(JSON.stringify(projection)).not.toContain('designer');
    expect(projection.form).not.toHaveProperty('formContent');
    expect(projection.actions).toEqual([]);
  });

  it('非法 JSON 产生空快照，而不是抛出或伪造值', () => {
    expect(parseWorkflowFormData('{bad')).toEqual({});
    expect(parseWorkflowFormData('[1,2]')).toEqual({});
    expect(normalizeFieldPermissions('{"days":"READONLY"}')).toEqual({
      days: 'readonly',
    });
  });

  it('待办详情缺失时给出失效原因并禁用动作', () => {
    const projection = projectWorkflowDetail({ item, panel: 'waiting' });
    expect(projection.invalidReason).toBe('任务详情未加载或已失效');
    expect(projection.actions.every((action) => !action.enabled)).toBe(true);
  });

  it('时间线仅投影附件 ID 等运行态信息并去重', () => {
    const history: FlowHisTaskInfo = {
      ...item,
      ext: 'file-1, file-2 file-1',
      taskId: 'his-task-1',
    };
    const projection = projectWorkflowDetail({
      flowInfo: { instanceId: 'instance-1', list: [history] },
      item,
      panel: 'copies',
    });
    expect(projection.timeline[0]?.attachmentIds).toEqual(['file-1', 'file-2']);
    expect(parseAttachmentIds(null)).toEqual([]);
  });

  it('只读投影回填字段标题，缺失或空标题回退技术 key', () => {
    const formContent = JSON.stringify({
      schemaVersion: 1,
      engine: 'form-create',
      engineVersion: '3.3.6',
      rule: [
        { type: 'inputNumber', field: 'days', title: '请假天数' },
        { type: 'input', field: 'reason', title: '' },
      ],
      option: {},
    });
    expect(workflowFieldTitleMap(formContent)).toEqual({
      days: '请假天数',
    });
    expect(workflowFieldTitleMap('{bad')).toEqual({});
    expect(workflowFieldTitleMap(null)).toEqual({});

    const withTitle = projectWorkflowForm(executionForm, null, {
      days: '请假天数',
    });
    expect(withTitle.fields.find((field) => field.key === 'days')?.label).toBe(
      '请假天数',
    );
    // 未命中与空标题都回退 key
    expect(
      withTitle.fields.find((field) => field.key === 'reason')?.label,
    ).toBe('reason');
    expect(
      projectWorkflowForm(executionForm, null, { days: '   ' }).fields.find(
        (field) => field.key === 'days',
      )?.label,
    ).toBe('days');
  });

  it('任务详情从执行表单固化 Schema 注入标题映射', () => {
    const form = executionForm.form;
    if (!form) throw new Error('夹具缺少执行表单');
    const projection = projectWorkflowDetail({
      executionForm: {
        ...executionForm,
        form: {
          ...form,
          formContent: JSON.stringify({
            schemaVersion: 1,
            engine: 'form-create',
            engineVersion: '3.3.6',
            rule: [{ type: 'inputNumber', field: 'days', title: '请假天数' }],
            option: {},
          }),
        },
      },
      item,
      panel: 'finished',
    });
    expect(
      projection.form.fields.find((field) => field.key === 'days')?.label,
    ).toBe('请假天数');
  });
});
